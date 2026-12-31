using System.Data.Common;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Persistence;

namespace Noetrum.Modules.Cmdb.Application;

/// <param name="Item">The item's fields, exactly as for a single upsert by external id.</param>
/// <param name="People">
/// Person fields by the subject the person signs in with, such as <c>{"used_by": "&lt;subject&gt;"}</c>, for integrations that don't know
/// Noetrum's person ids. A null or unknown subject clears the field.
/// </param>
public sealed record CiBatchUpsertEntry(string ExternalId, CreateConfigurationItemRequest Item, IReadOnlyDictionary<string, string?>? People = null);

/// <param name="Mode">Whether existing items are replaced, or only the fields sent are changed.</param>
/// <param name="Issuer">Who issues the sign-ins of the <c>people</c> named; needed with them.</param>
/// <param name="SubjectClaim">The claim their subjects come from; must be the one sign-ins are identified by.</param>
public sealed record CiBatchUpsertRequest(
    IReadOnlyList<CiBatchUpsertEntry> Items, CiBatchUpsertMode Mode = CiBatchUpsertMode.Replace, string? Issuer = null, string? SubjectClaim = null);

[JsonConverter(typeof(JsonStringEnumConverter<CiBatchUpsertMode>))]
public enum CiBatchUpsertMode
{
    /// <summary>The request holds everything about the item: what it leaves out is cleared.</summary>
    Replace = 0,

    /// <summary>
    /// The integration knows only some of the fields: what it leaves out is kept as people or rules set it. An
    /// extension field sent as null is cleared.
    /// </summary>
    Merge = 1,
}

/// <summary>What became of one entry of a configuration item batch upsert.</summary>
/// <remarks>Extensible: clients should tolerate outcomes added later.</remarks>
public enum CiBatchUpsertOutcome
{
    Created = 0,
    Updated = 1,
    Failed = 2,

    /// <summary>An existing item was recognized by its type's identification rules, linked and updated. Other integrations may sync it too.</summary>
    Matched = 3,
}

/// <param name="Errors">Why the entry failed, by field (empty key for the entry as a whole).</param>
public sealed record CiBatchUpsertResult(string ExternalId, CiBatchUpsertOutcome Outcome, Guid? ItemId, IReadOnlyDictionary<string, string[]>? Errors = null);

public sealed record CiBatchUpsertResponse(IReadOnlyList<CiBatchUpsertResult> Items);

public sealed partial class CmdbService
{
    public const int MaxBatchUpsert = 100;

    /// <summary>
    /// Upserts many items by the calling integration's external ids, each exactly as a single
    /// <c>PUT /cmdb/items/external/{id}</c> without If-Match would. Entries are independent: one failing doesn't undo
    /// the others, and each result says what happened, so a discovery tool can retry just the failures.
    /// </summary>
    public async Task<CmdbResult<CiBatchUpsertResponse>> UpsertBatchAsync(CiBatchUpsertRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Items is not { Count: > 0 and <= MaxBatchUpsert } entries)
        {
            return CmdbError.Invalid("items", $"Send between 1 and {MaxBatchUpsert} items.");
        }

        // Entries without an id fail on their own below, rather than counting as repeats of each other.
        var duplicates = entries.Where(e => e?.ExternalId is not null).GroupBy(e => e!.ExternalId, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicates.Count > 0)
        {
            return CmdbError.Invalid("items", $"Each external id may appear once per batch; repeated: {string.Join(", ", duplicates.Take(5))}.");
        }

        // The caller check would fail every entry the same way, so it's made once, up front.
        if (!(await currentCaller.GetAsync(cancellationToken)).IsServicePrincipal)
        {
            return CmdbError.Forbidden("External ids belong to integrations: call with an integration client's token or API key.");
        }

        if (!Enum.IsDefined(request.Mode))
        {
            return CmdbError.Invalid("mode", "Mode must be Replace or Merge.");
        }

        var (people, peopleError) = await ResolvePeopleAsync(request, cancellationToken);
        if (people is null)
        {
            return peopleError!;
        }

        var results = new List<CiBatchUpsertResult>(entries.Count);
        foreach (var entry in entries)
        {
            if (entry?.ExternalId is not { } externalId || entry.Item is null)
            {
                results.Add(new CiBatchUpsertResult(entry?.ExternalId ?? string.Empty, CiBatchUpsertOutcome.Failed, null,
                    new Dictionary<string, string[]> { [string.Empty] = ["Each entry needs an externalId and an item."] }));
                continue;
            }

            // Each entry starts clean, so a failed one leaves nothing tracked for the next to save.
            db.ChangeTracker.Clear();
            try
            {
                var result = await UpsertByExternalIdAsync(externalId, WithPeople(entry.Item, entry.People, people), ifMatch: null, cancellationToken, merge: request.Mode == CiBatchUpsertMode.Merge);
                results.Add(result.Value is { } upserted
                    ? new CiBatchUpsertResult(externalId, upserted.Created ? CiBatchUpsertOutcome.Created : upserted.Matched ? CiBatchUpsertOutcome.Matched : CiBatchUpsertOutcome.Updated, upserted.Item.Item.Id)
                    : new CiBatchUpsertResult(externalId, CiBatchUpsertOutcome.Failed, null, result.Error?.Errors));
            }
            catch (Exception ex) when (ex is DbUpdateException or DbException)
            {
                // The database refused this entry (a repeated race, a timeout); earlier entries are already saved, so
                // report it as failed rather than failing the request and hiding which ones landed.
                db.ChangeTracker.Clear();
                LogBatchEntryFailed(logger, externalId, ex);
                results.Add(new CiBatchUpsertResult(externalId, CiBatchUpsertOutcome.Failed, null,
                    new Dictionary<string, string[]> { [string.Empty] = ["This entry couldn't be saved; try it again."] }));
            }
        }

        var created = results.Count(r => r.Outcome == CiBatchUpsertOutcome.Created);
        var updated = results.Count(r => r.Outcome == CiBatchUpsertOutcome.Updated);
        var matched = results.Count(r => r.Outcome == CiBatchUpsertOutcome.Matched);
        LogBatchUpsert(logger, created, updated, matched, results.Count - created - updated - matched);
        return new CiBatchUpsertResponse(results);
    }

    [LoggerMessage(EventId = 12030, Level = LogLevel.Information, Message = "Configuration item batch upsert: {Created} created, {Updated} updated, {Matched} matched, {Failed} failed")]
    private static partial void LogBatchUpsert(ILogger logger, int created, int updated, int matched, int failed);

    [LoggerMessage(EventId = 12031, Level = LogLevel.Warning, Message = "Batch upsert entry {ExternalId} couldn't be saved")]
    private static partial void LogBatchEntryFailed(ILogger logger, string externalId, Exception exception);
}
