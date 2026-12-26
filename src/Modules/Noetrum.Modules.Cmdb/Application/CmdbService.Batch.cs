using Microsoft.Extensions.Logging;

namespace Noetrum.Modules.Cmdb.Application;

/// <param name="Item">The item's fields, exactly as for a single upsert by external id.</param>
public sealed record CiBatchUpsertEntry(string ExternalId, CreateConfigurationItemRequest Item);

public sealed record CiBatchUpsertRequest(IReadOnlyList<CiBatchUpsertEntry> Items);

/// <summary>What became of one entry of a configuration item batch upsert.</summary>
/// <remarks>Extensible: clients should tolerate outcomes added later.</remarks>
public enum CiBatchUpsertOutcome
{
    Created = 0,
    Updated = 1,
    Failed = 2,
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

        var duplicates = entries.GroupBy(e => e?.ExternalId, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicates.Count > 0)
        {
            return CmdbError.Invalid("items", $"Each external id may appear once per batch; repeated: {string.Join(", ", duplicates.Take(5))}.");
        }

        // The caller check would fail every entry the same way, so it's made once, up front.
        if (!(await currentCaller.GetAsync(cancellationToken)).IsServicePrincipal)
        {
            return CmdbError.Forbidden("External ids belong to integrations: call with an integration client's token or API key.");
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
            var result = await UpsertByExternalIdAsync(externalId, entry.Item, ifMatch: null, cancellationToken);
            results.Add(result.Value is { } upserted
                ? new CiBatchUpsertResult(externalId, upserted.Created ? CiBatchUpsertOutcome.Created : CiBatchUpsertOutcome.Updated, upserted.Item.Item.Id)
                : new CiBatchUpsertResult(externalId, CiBatchUpsertOutcome.Failed, null, result.Error?.Errors));
        }

        var created = results.Count(r => r.Outcome == CiBatchUpsertOutcome.Created);
        var updated = results.Count(r => r.Outcome == CiBatchUpsertOutcome.Updated);
        LogBatchUpsert(logger, created, updated, results.Count - created - updated);
        return new CiBatchUpsertResponse(results);
    }

    [LoggerMessage(EventId = 12030, Level = LogLevel.Information, Message = "Configuration item batch upsert: {Created} created, {Updated} updated, {Failed} failed")]
    private static partial void LogBatchUpsert(ILogger logger, int created, int updated, int failed);
}
