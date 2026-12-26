using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="Item">The work item as for a single upsert: create fields, or the merge patch for an existing item.</param>
public sealed record BatchUpsertEntry(string ExternalId, JsonObject Item);

public sealed record BatchUpsertRequest(IReadOnlyList<BatchUpsertEntry> Items);

/// <summary>What became of one entry of a batch upsert.</summary>
/// <remarks>Extensible: clients should tolerate outcomes added later.</remarks>
public enum BatchUpsertOutcome
{
    Created = 0,
    Updated = 1,
    Failed = 2,
}

/// <param name="Errors">Why the entry failed, by field (empty key for the entry as a whole).</param>
public sealed record BatchUpsertResult(string ExternalId, BatchUpsertOutcome Outcome, Guid? WorkItemId, IReadOnlyDictionary<string, string[]>? Errors = null);

public sealed record BatchUpsertResponse(IReadOnlyList<BatchUpsertResult> Items);

public sealed partial class WorkItemService
{
    public const int MaxBatchUpsert = 100;

    /// <summary>
    /// Upserts many items of one type by the calling integration's external ids, each exactly as a single
    /// <c>PUT .../external/{id}</c> without preconditions would. Entries are independent: one failing doesn't undo the
    /// others, and each result says what happened, so a sync tool can retry just the failures.
    /// </summary>
    public async Task<WorkItemResult<BatchUpsertResponse>> UpsertBatchAsync(string typeKey, BatchUpsertRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Items is not { Count: > 0 and <= MaxBatchUpsert } entries)
        {
            return WorkItemError.Invalid("items", $"Send between 1 and {MaxBatchUpsert} items.");
        }

        var duplicates = entries.GroupBy(e => e?.ExternalId, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicates.Count > 0)
        {
            return WorkItemError.Invalid("items", $"Each external id may appear once per batch; repeated: {string.Join(", ", duplicates.Take(5))}.");
        }

        // Checks the whole batch would fail on are made once, up front.
        if (!(await currentCaller.GetAsync(cancellationToken)).IsServicePrincipal)
        {
            return WorkItemError.Forbidden("External ids belong to integrations: call with an integration client's token or API key.");
        }

        if (await FindWorkItemTypeAsync(typeKey, cancellationToken) is null)
        {
            return TypeNotFound;
        }

        var results = new List<BatchUpsertResult>(entries.Count);
        foreach (var entry in entries)
        {
            if (entry?.ExternalId is not { } externalId || entry.Item is null)
            {
                results.Add(new BatchUpsertResult(entry?.ExternalId ?? string.Empty, BatchUpsertOutcome.Failed, null,
                    new Dictionary<string, string[]> { [string.Empty] = ["Each entry needs an externalId and an item."] }));
                continue;
            }

            // Each entry starts clean, so a failed one leaves nothing behind for the next to save.
            db.ChangeTracker.Clear();
            var result = await UpsertByExternalIdAsync(typeKey, externalId, entry.Item, ifMatch: null, ifNoneMatch: null, cancellationToken);
            results.Add(result.Value is { } upserted
                ? new BatchUpsertResult(externalId, upserted.Created ? BatchUpsertOutcome.Created : BatchUpsertOutcome.Updated, upserted.Item.Item.Id)
                : new BatchUpsertResult(externalId, BatchUpsertOutcome.Failed, null, result.Error?.Errors));
        }

        var created = results.Count(r => r.Outcome == BatchUpsertOutcome.Created);
        var updated = results.Count(r => r.Outcome == BatchUpsertOutcome.Updated);
        LogBatchUpsert(logger, typeKey, created, updated, results.Count - created - updated);
        return new BatchUpsertResponse(results);
    }

    [LoggerMessage(EventId = 4193, Level = LogLevel.Information, Message = "Batch upsert of {TypeKey}: {Created} created, {Updated} updated, {Failed} failed")]
    private static partial void LogBatchUpsert(ILogger logger, string typeKey, int created, int updated, int failed);
}
