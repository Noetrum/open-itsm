using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Cmdb.Contracts;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>
/// Sync for discovery tools and other integrations: items addressed by the integration's own id. External ids are
/// namespaced by the caller's client id, so one integration can't read or overwrite another's items here, and the id-based update refuses
/// integrations other than the owner too.
/// </summary>
public sealed partial class CmdbService
{
    public async Task<CmdbResult<VersionedConfigurationItem>> GetByExternalIdAsync(string externalId, CancellationToken cancellationToken)
    {
        var (source, sourceError) = await ExternalSourceAsync(externalId, cancellationToken);
        if (source is null)
        {
            return sourceError ?? CmdbError.NotFound;
        }

        return await db.Items.AsNoTracking().Include(i => i.Sources)
            .SingleOrDefaultAsync(i => i.Sources.Any(s => s.Source == source && s.ExternalId == externalId), cancellationToken) is { } item
            ? await ToVersionedAsync(item, cancellationToken)
            : CmdbError.NotFound;
    }

    /// <summary>
    /// Creates the item linked to <paramref name="externalId"/> for the calling integration, or replaces its fields.
    /// <paramref name="ifMatch"/> is optional (sync tools usually overwrite); when sent it must match. The type can't change.
    /// <paramref name="merge"/> changes only what the request names on an item that exists (see <see cref="ToUpdate"/>).
    /// </summary>
    public async Task<CmdbResult<UpsertedConfigurationItem>> UpsertByExternalIdAsync(
        string externalId, CreateConfigurationItemRequest request, string? ifMatch, CancellationToken cancellationToken, bool merge = false)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (source, sourceError) = await ExternalSourceAsync(externalId, cancellationToken);
        if (source is null)
        {
            return sourceError ?? CmdbError.Forbidden("Only integrations can link external ids.");
        }

        // A concurrent upsert of the same id can create it first; then this one becomes an update.
        for (var attempt = 0; ; attempt++)
        {
            // The row lock queues concurrent syncs of one item, so a sync that sent no If-Match never fails on a version race.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var item = await LockLinkedAsync(source, externalId, cancellationToken);
            if (item is not null)
            {
                if (request.TypeKey is { } typeKey && !string.Equals(typeKey, item.TypeKey, StringComparison.Ordinal))
                {
                    return CmdbError.Conflict($"'{externalId}' is a {item.TypeKey}; an item's type can't change.");
                }

                var (update, sent) = ToUpdate(item, request, merge);
                var replaced = await ReplaceAsync(item, update, sent, ifMatch, bySync: true, cancellationToken);
                if (replaced.Value is not { } value)
                {
                    return replaced.Error ?? CmdbError.NotFound;
                }

                await transaction.CommitAsync(cancellationToken);
                return new UpsertedConfigurationItem(value, Created: false);
            }

            if (!string.IsNullOrWhiteSpace(ifMatch))
            {
                return CmdbError.PreconditionFailedBecause($"Nothing is linked to '{externalId}' yet, so If-Match can't match.");
            }

            // Before creating, recognize an item of the same type by the type's identification rules: one nobody syncs, or
            // one whose integrations the type's order lists together with this one.
            var (claim, identifyError, raced) = await IdentifyAsync(source, externalId, request, cancellationToken);
            if (identifyError is not null)
            {
                return identifyError;
            }

            if (raced && attempt == 0)
            {
                // A concurrent upsert of this external id claimed the item after the lookup above; now it's an update.
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                LogExternalRace(logger, source, externalId);
                continue;
            }

            if (raced)
            {
                return CmdbError.Conflict($"'{externalId}' changed while it was being synced; send it again.");
            }

            if (claim is not null)
            {
                // Saved on its own first: the replace below reverts the entry when the sent fields change nothing.
                var linkedAt = timeProvider.GetUtcNow();
                var changed = claim.Sources.Count == 0 ? LinkedFields : SourceFields;
                claim.LinkExternal(OrderedIds.Next(linkedAt), source, externalId, linkedAt);
                db.Entry(claim).Property(i => i.UpdatedAt).IsModified = true;
                db.EnqueueEvent(CmdbEvents.Updated, new CmdbEvents.UpdatedPayload(claim.Id, claim.TypeKey, changed, claim.Status.ToString()), linkedAt);
                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException ex) when (attempt == 0 && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    // A concurrent upsert of the same external id created or claimed an item first; retry as an update.
                    await transaction.RollbackAsync(cancellationToken);
                    db.ChangeTracker.Clear();
                    LogExternalRace(logger, source, externalId);
                    continue;
                }

                var (update, sent) = ToUpdate(claim, request, merge);
                var claimed = await ReplaceAsync(claim, update, sent, ifMatch: null, bySync: true, cancellationToken);
                if (claimed.Value is not { } claimedValue)
                {
                    return claimed.Error ?? CmdbError.NotFound;
                }

                await transaction.CommitAsync(cancellationToken);
                LogExternalClaimed(logger, claim.Id, source, externalId);
                return new UpsertedConfigurationItem(claimedValue, Created: false, Matched: true);
            }

            try
            {
                var created = await CreateAsync(request, (source, externalId), cancellationToken);
                if (created.Value is not { } value)
                {
                    return created.Error ?? CmdbError.NotFound;
                }

                await transaction.CommitAsync(cancellationToken);
                LogExternalLinked(logger, value.Item.Id, source, externalId);
                return new UpsertedConfigurationItem(value, Created: true);
            }
            catch (DbUpdateException ex) when (attempt == 0 && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                LogExternalRace(logger, source, externalId);
            }
        }
    }

    /// <summary>
    /// Locks the item an integration's external id is linked to for the caller's transaction, with its links as they are
    /// under the lock. Null when nothing is linked, also when the link went while waiting for the lock.
    /// </summary>
    private async Task<ConfigurationItem?> LockLinkedAsync(string source, string externalId, CancellationToken cancellationToken)
    {
        // Locked by id, not through a join: after waiting, Postgres could pair the new item with an old link.
        var id = await db.ItemSources.AsNoTracking().Where(s => s.Source == source && s.ExternalId == externalId).Select(s => (Guid?)s.ItemId).SingleOrDefaultAsync(cancellationToken);
        if (id is not { } itemId)
        {
            return null;
        }

        var item = await db.Items.FromSql($"SELECT i.*, i.xmin FROM cmdb.configuration_items i WHERE id = {itemId} FOR UPDATE").SingleAsync(cancellationToken);
        await db.Entry(item).Collection(i => i.Sources).LoadAsync(cancellationToken);
        if (item.SourceOf(source)?.ExternalId == externalId)
        {
            return item;
        }

        db.ChangeTracker.Clear();
        return null;
    }

    /// <summary>
    /// Detaches an item from an integration that syncs it, for example after an identification rule linked the wrong
    /// item. Only people may: an integration could otherwise free another's items for itself. Its next sync of that
    /// external id creates a new item (or, by the rules, links one again). <paramref name="source"/> may be left out when
    /// only one integration syncs the item.
    /// </summary>
    public async Task<CmdbResult<VersionedConfigurationItem>> UnlinkExternalAsync(Guid id, string? source, string? ifMatch, CancellationToken cancellationToken)
    {
        if ((await currentCaller.GetAsync(cancellationToken)).IsServicePrincipal)
        {
            return CmdbError.Forbidden("Only people can unlink an item from its integration.");
        }

        var item = await db.Items.Include(i => i.Sources).SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (item is null)
        {
            return CmdbError.NotFound;
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return CmdbError.PreconditionRequired;
        }

        if (!EntityTag.TryParse(ifMatch, out var expected) || expected != item.Version)
        {
            return CmdbError.PreconditionFailed;
        }

        if (item.Sources.Count == 0)
        {
            return CmdbError.Conflict("No integration syncs this item.");
        }

        if (string.IsNullOrWhiteSpace(source) && item.Sources.Count > 1)
        {
            return CmdbError.Conflict("Several integrations sync this item. Say which one to unlink in 'source'.");
        }

        var link = string.IsNullOrWhiteSpace(source) ? item.Sources[0] : item.SourceOf(source);
        if (link is null)
        {
            return CmdbError.Conflict($"'{source}' doesn't sync this item.");
        }

        var now = timeProvider.GetUtcNow();
        var (previous, previousSource, wasMissing) = (ToRecord(item), item.ExternalSource, item.MissingSince is not null);
        item.UnlinkExternal(link);

        // It may have been the only one that still had the item.
        if (!wasMissing && await SettleMissingAsync(item, previous, now, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        // Always written, so the ETag changes and a sync at the same moment can't be overlooked.
        db.Entry(item).Property(i => i.UpdatedAt).IsModified = true;
        string[] changed = [.. item.ExternalSource == previousSource ? SourceFields : LinkedFields, .. ChangedFields(previous, ToRecord(item))];
        db.EnqueueEvent(CmdbEvents.Updated, new CmdbEvents.UpdatedPayload(item.Id, item.TypeKey, changed, item.Status.ToString()), now);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CmdbError.PreconditionFailed;
        }

        LogExternalUnlinked(logger, id, link.Source);
        return await ToVersionedAsync(item, cancellationToken);
    }

    [LoggerMessage(EventId = 12023, Level = LogLevel.Information, Message = "Unlinked configuration item {ItemId} from {Source}")]
    private static partial void LogExternalUnlinked(ILogger logger, Guid itemId, string source);

    /// <summary>The fields a claim changes, reported in its update event.</summary>
    private static readonly string[] LinkedFields = ["externalSource", "externalId"];

    /// <summary>What changes when an integration other than the first starts or stops sharing an item.</summary>
    private static readonly string[] SourceFields = ["sources"];

    private async Task<(string? Source, CmdbError? Error)> ExternalSourceAsync(string externalId, CancellationToken cancellationToken)
    {
        var caller = await currentCaller.GetAsync(cancellationToken);
        if (!caller.IsServicePrincipal || string.IsNullOrEmpty(caller.ClientId) || caller.ClientId.Length > ConfigurationItem.ExternalSourceMaxLength)
        {
            return (null, CmdbError.Forbidden("External ids belong to integrations: call with an integration client's token or API key."));
        }

        return ConfigurationItem.IsValidExternalId(externalId)
            ? (caller.ClientId, null)
            : (null, CmdbError.Invalid("externalId", $"External ids are 1-{ConfigurationItem.ExternalIdMaxLength} characters, without slashes, control characters or surrounding spaces."));
    }

    [LoggerMessage(EventId = 12020, Level = LogLevel.Information, Message = "Created configuration item {ItemId} linked to {ExternalId} in {Source}")]
    private static partial void LogExternalLinked(ILogger logger, Guid itemId, string source, string externalId);

    [LoggerMessage(EventId = 12022, Level = LogLevel.Information, Message = "Linked configuration item {ItemId} to {ExternalId} in {Source} by its identification rules")]
    private static partial void LogExternalClaimed(ILogger logger, Guid itemId, string source, string externalId);

    [LoggerMessage(EventId = 12021, Level = LogLevel.Information, Message = "Upsert of {ExternalId} in {Source} raced another request; retrying as an update")]
    private static partial void LogExternalRace(ILogger logger, string source, string externalId);
}
