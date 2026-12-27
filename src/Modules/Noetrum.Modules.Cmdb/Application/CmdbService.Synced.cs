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
/// <param name="Status">Set on the items, <c>Inactive</c> or <c>Retired</c>, until they're synced again; omit it to only record that they're missing.</param>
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

        var items = db.Items.AsNoTracking().Where(i => i.ExternalSource == source && i.ExternalId != null);
        if (after is { } cursor)
        {
            items = items.Where(i => i.Id > cursor);
        }

        var page = await items.OrderBy(i => i.Id).Take(take + 1)
            .Select(i => new SyncedItemDto(i.Id, i.ExternalId!, i.TypeKey, i.Status, i.LastSeenAt, i.MissingSince))
            .ToListAsync(cancellationToken);
        return new SyncedItemPage([.. page.Take(take)], page.Count > take ? page[take - 1].Id : null);
    }

    /// <summary>
    /// Records that the integration's system no longer has these items. They keep their data, and the status they had
    /// comes back when the integration syncs them again, unless a person changed it in between.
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
            db.ChangeTracker.Clear();
            var item = await db.Items.SingleOrDefaultAsync(i => i.ExternalSource == source && i.ExternalId == externalId, cancellationToken);
            if (item?.MissingSince is not null)
            {
                already++;
            }
            else if (item is null)
            {
                failed.Add(new MissingItemFailure(externalId, CmdbError.NotFound.Errors));
            }
            else if (await MarkMissingAsync(item, request.Status, cancellationToken) is { } error)
            {
                failed.Add(new MissingItemFailure(externalId, error.Errors));
            }
            else
            {
                marked++;
            }
        }

        db.ChangeTracker.Clear();
        LogReportedMissing(logger, source, marked, already, failed.Count);
        return new ReportMissingItemsResponse(marked, already, failed);
    }

    private async Task<CmdbError?> MarkMissingAsync(ConfigurationItem item, CiStatus? status, CancellationToken cancellationToken)
    {
        var previous = ToRecord(item);
        var now = timeProvider.GetUtcNow();
        item.MarkMissing(status, now);
        if (item.Status.ToString() != (string?)previous["status"])
        {
            // The type's rules may react to the status, for example by dating the retirement.
            if (await PrepareAsync(item, previous, cancellationToken) is { } invalid)
            {
                return invalid;
            }

            db.EnqueueEvent(CmdbEvents.Updated, new CmdbEvents.UpdatedPayload(item.Id, item.TypeKey, ChangedFields(previous, ToRecord(item)), item.Status.ToString()), now);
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

    /// <summary>What an existing item becomes when its integration sends it.</summary>
    /// <param name="merge">Keep what the request leaves out, and extension fields it doesn't name; null clears one it does.</param>
    private static UpdateConfigurationItemRequest ToUpdate(ConfigurationItem item, CreateConfigurationItemRequest request, bool merge)
    {
        // An item that was missing gets back the status it had.
        var status = request.Status ?? item.StatusBeforeMissing;
        if (!merge)
        {
            return new UpdateConfigurationItemRequest(request.Name, request.Description, status, request.OwnerGroupId, request.Ext);
        }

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

        return new UpdateConfigurationItemRequest(request.Name ?? item.Name, request.Description ?? item.Description, status, request.OwnerGroupId ?? item.OwnerGroupId, ext);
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

    [LoggerMessage(EventId = 12040, Level = LogLevel.Information, Message = "{Source} reported missing configuration items: {Marked} marked, {Already} already missing, {Failed} failed")]
    private static partial void LogReportedMissing(ILogger logger, string source, int marked, int already, int failed);
}
