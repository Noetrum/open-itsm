using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Cmdb.Contracts;
using Noetrum.Modules.Cmdb.Domain;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>An item the calling integration syncs.</summary>
/// <param name="MissingSince">When the integration reported that its system no longer has the item; null while it does.</param>
public sealed record SyncedItemDto(Guid Id, string ExternalId, string TypeKey, CiStatus Status, DateTimeOffset? LastSeenAt, DateTimeOffset? MissingSince);

/// <param name="Next">Pass as <c>after</c> for the next page; null on the last.</param>
public sealed record SyncedItemPage(IReadOnlyList<SyncedItemDto> Items, Guid? Next);

/// <param name="ExternalIds">Up to 100 ids the integration's system no longer has.</param>
/// <param name="Status">
/// Set on the items, <c>Inactive</c> or <c>Retired</c>, until they're synced again; omit it to only record that they're missing. An item
/// other integrations sync gets it once none of them has the item, from the highest of them in the type's order; a status held by people the
/// order puts higher stays.
/// </param>
public sealed record ReportMissingItemsRequest(IReadOnlyList<string> ExternalIds, CiStatus? Status = null);

/// <param name="Marked">Items newly recorded as missing.</param>
/// <param name="AlreadyMissing">Items reported earlier, left as they are.</param>
public sealed record ReportMissingItemsResponse(int Marked, int AlreadyMissing, IReadOnlyList<MissingItemFailure> Failed);

/// <param name="Errors">Why the item wasn't marked, by field (empty key for the item as a whole).</param>
public sealed record MissingItemFailure(string ExternalId, IReadOnlyDictionary<string, string[]> Errors);

/// <summary>What a sync needs to notice that its system no longer has an item, without reading the rest of the CMDB.</summary>
public sealed partial class CmdbService
{
    public const int MaxSyncedPageSize = 1000;

    /// <summary>The calling integration's own items, by id.</summary>
    public async Task<CmdbResult<SyncedItemPage>> ListSyncedAsync(Guid? after, int? limit, CancellationToken cancellationToken)
    {
        if (await SourceAsync(cancellationToken) is not { } source)
        {
            return IntegrationsOnly();
        }

        var take = limit ?? MaxSyncedPageSize;
        if (take is < 1 or > MaxSyncedPageSize)
        {
            return CmdbError.Invalid("limit", $"Limit must be between 1 and {MaxSyncedPageSize}.");
        }

        var links = db.ItemSources.AsNoTracking().Where(s => s.Source == source);
        if (after is { } cursor)
        {
            links = links.Where(s => s.ItemId > cursor);
        }

        // Seen and missing are the caller's own: another integration still having the item says nothing about this one's system.
        var page = await links.OrderBy(s => s.ItemId).Take(take + 1)
            .Join(db.Items, s => s.ItemId, i => i.Id, (s, i) => new { s, i })
            .OrderBy(x => x.s.ItemId)
            .Select(x => new SyncedItemDto(x.i.Id, x.s.ExternalId, x.i.TypeKey, x.i.Status, x.s.LastSeenAt, x.s.MissingSince))
            .ToListAsync(cancellationToken);
        return new SyncedItemPage([.. page.Take(take)], page.Count > take ? page[take - 1].Id : null);
    }

    /// <summary>
    /// Records that the integration's system no longer has these items. They keep their data, and the status they had
    /// comes back when an integration syncs them again, unless a person changed it in between. An item other
    /// integrations still have keeps its status: the status is set once none of them has it.
    /// </summary>
    public async Task<CmdbResult<ReportMissingItemsResponse>> ReportMissingAsync(ReportMissingItemsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await SourceAsync(cancellationToken) is not { } source)
        {
            return IntegrationsOnly();
        }

        if (request.ExternalIds is not { Count: > 0 and <= MaxBatchUpsert } ids || ids.Any(id => id is null))
        {
            return CmdbError.Invalid("externalIds", $"Send between 1 and {MaxBatchUpsert} ids.");
        }

        if (request.Status is not (null or CiStatus.Inactive or CiStatus.Retired))
        {
            return CmdbError.Invalid("status", "Status must be Inactive or Retired, or left out.");
        }

        var (marked, already) = (0, 0);
        var failed = new List<MissingItemFailure>();
        foreach (var externalId in ids.Distinct(StringComparer.Ordinal))
        {
            // Each item is saved by itself, so one that can't be marked doesn't hold back the rest.
            // The lock lets integrations reporting one item at the same time see each other's reports.
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var item = await LockLinkedAsync(source, externalId, cancellationToken);
            var link = item?.SourceOf(source);
            if (link?.MissingSince is not null)
            {
                already++;
            }
            else if (item is null || link is null)
            {
                failed.Add(new MissingItemFailure(externalId, CmdbError.NotFound.Errors));
            }
            else if (await MarkMissingAsync(item, link, request.Status, cancellationToken) is { } error)
            {
                failed.Add(new MissingItemFailure(externalId, error.Errors));
            }
            else
            {
                await transaction.CommitAsync(cancellationToken);
                marked++;
            }
        }

        db.ChangeTracker.Clear();
        LogReportedMissing(logger, source, marked, already, failed.Count);
        return new ReportMissingItemsResponse(marked, already, failed);
    }

    private async Task<CmdbError?> MarkMissingAsync(ConfigurationItem item, ItemSource link, CiStatus? status, CancellationToken cancellationToken)
    {
        var previous = ToRecord(item);
        var now = timeProvider.GetUtcNow();
        item.MarkMissing(link, status, now);

        // Written even when the summary on the item doesn't change, so edits based on the old links conflict.
        db.Entry(item).Property(i => i.UpdatedAt).IsModified = true;
        if (await SettleMissingAsync(item, previous, now, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (ChangedFields(previous, ToRecord(item)) is { Count: > 0 } changed)
        {
            db.EnqueueEvent(CmdbEvents.Updated, new CmdbEvents.UpdatedPayload(item.Id, item.TypeKey, changed, item.Status.ToString()), now);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            LogConflict(logger, item.Id);
            return CmdbError.PreconditionFailed;
        }
    }

    /// <summary>Puts an item in the status its integrations asked for if, with the last change to its links, none of them has it any more.</summary>
    private async Task<CmdbError?> SettleMissingAsync(ConfigurationItem item, JsonObject previous, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (item.MissingSince is null || await CiTypeAsync(item.TypeKey, cancellationToken) is not { } type
            || new FieldPrecedence(item, await EffectiveOrderAsync(type, cancellationToken)).MissingStatus() is not { } status)
        {
            return null;
        }

        item.ApplyMissingStatus(status, now);
        if (item.Status.ToString() == (string?)previous["status"])
        {
            return null;
        }

        // The type's rules may react to the status, for example by dating the retirement.
        if (await PrepareAsync(item, previous, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        item.SetFieldSources(FieldPrecedence.Prune(item.FieldSources.DeepClone().AsObject(), item.Ext));
        return null;
    }

    /// <summary>What an existing item becomes when its integration sends it.</summary>
    /// <param name="merge">Keep what the request leaves out, and extension fields it doesn't name; null clears one it does.</param>
    /// <returns>The whole item, and the fields the integration itself sent.</returns>
    private static (UpdateConfigurationItemRequest Request, IReadOnlySet<string> Sent) ToUpdate(ConfigurationItem item, CreateConfigurationItemRequest request, bool merge)
    {
        // An item that was missing gets back the status it had.
        var status = request.Status ?? item.StatusBeforeMissing;
        if (!merge)
        {
            // Everything left out is cleared, so it all counts as sent; a status that comes back by itself doesn't.
            var all = item.Ext.Select(p => p.Key).Concat((request.Ext ?? []).Select(p => p.Key)).Select(FieldPrecedence.Ext)
                .Concat([FieldPrecedence.Name, FieldPrecedence.Description, FieldPrecedence.OwnerGroup]).ToHashSet(StringComparer.Ordinal);
            if (request.Status is not null)
            {
                all.Add(FieldPrecedence.Status);
            }

            return (new UpdateConfigurationItemRequest(request.Name, request.Description, status, request.OwnerGroupId, request.Ext), all);
        }

        var sent = (request.Ext ?? []).Select(p => FieldPrecedence.Ext(p.Key)).ToHashSet(StringComparer.Ordinal);
        void Named(string field, bool given)
        {
            if (given)
            {
                sent.Add(field);
            }
        }

        Named(FieldPrecedence.Name, request.Name is not null);
        Named(FieldPrecedence.Description, request.Description is not null);
        Named(FieldPrecedence.Status, request.Status is not null);
        Named(FieldPrecedence.OwnerGroup, request.OwnerGroupId is not null);
        var ext = item.Ext.DeepClone().AsObject();
        foreach (var (key, value) in request.Ext ?? [])
        {
            if (value is null)
            {
                ext.Remove(key);
            }
            else
            {
                ext[key] = value.DeepClone();
            }
        }

        return (new UpdateConfigurationItemRequest(request.Name ?? item.Name, request.Description ?? item.Description, status, request.OwnerGroupId ?? item.OwnerGroupId, ext), sent);
    }

    /// <summary>
    /// Turns the people a batch names by sign-in subject into person ids. Someone unknown clears the field: whoever
    /// was there before is no longer right.
    /// </summary>
    private async Task<(IReadOnlyDictionary<string, Guid>? People, CmdbError? Error)> ResolvePeopleAsync(CiBatchUpsertRequest request, CancellationToken cancellationToken)
    {
        var subjects = request.Items.SelectMany(i => i?.People?.Values ?? []).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (subjects.Count == 0)
        {
            return (new Dictionary<string, Guid>(), null);
        }

        if (string.IsNullOrWhiteSpace(request.Issuer))
        {
            return (null, CmdbError.Invalid("issuer", "Say which issuer the people named sign in with."));
        }

        var claim = security.CurrentValue.SubjectClaimType;
        if (!string.Equals(request.SubjectClaim, claim, StringComparison.Ordinal))
        {
            return (null, CmdbError.Invalid("subjectClaim", $"Sign-ins are identified by the '{claim}' claim (Security:SubjectClaimType), so people named by '{request.SubjectClaim}' can't be found."));
        }

        return (await directory.FindPeopleAsync(request.Issuer, subjects, cancellationToken), null);
    }

    private static CreateConfigurationItemRequest WithPeople(CreateConfigurationItemRequest item, IReadOnlyDictionary<string, string?>? named, IReadOnlyDictionary<string, Guid> people)
    {
        if (named is not { Count: > 0 })
        {
            return item;
        }

        var ext = item.Ext?.DeepClone().AsObject() ?? [];
        foreach (var (field, subject) in named)
        {
            ext[field] = subject is not null && people.TryGetValue(subject, out var id) ? JsonValue.Create(id.ToString()) : null;
        }

        return item with { Ext = ext };
    }

    private async Task<string?> SourceAsync(CancellationToken cancellationToken)
    {
        var caller = await currentCaller.GetAsync(cancellationToken);
        return caller.IsServicePrincipal && caller.ClientId is { Length: > 0 and <= ConfigurationItem.ExternalSourceMaxLength } source ? source : null;
    }

    private static CmdbError IntegrationsOnly() =>
        CmdbError.Forbidden("External ids belong to integrations: call with an integration client's token or API key.");

    [LoggerMessage(EventId = 12032, Level = LogLevel.Information, Message = "{Source} reported missing configuration items: {Marked} marked, {Already} already missing, {Failed} failed")]
    private static partial void LogReportedMissing(ILogger logger, string source, int marked, int already, int failed);
}
