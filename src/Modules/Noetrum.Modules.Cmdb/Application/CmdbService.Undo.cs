using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Persistence;
using Noetrum.Persistence.BulkRuns;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>Undoing bulk updates and commands run on many items, each item as an edit by the caller.</summary>
public sealed partial class CmdbService
{
    private static readonly string[] UndoableFields = ["name", "description", "status", "ownerGroupId", "ext"];

    public async Task<IReadOnlyList<BulkRunDto>> ListRunsAsync(CancellationToken cancellationToken)
    {
        var (me, anyones) = await RunReachAsync(cancellationToken);
        var runs = await BulkRunStore.ListAsync(db, me, anyones, timeProvider.GetUtcNow(), cancellationToken);
        var people = await directory.GetPeopleAsync(runs.Select(r => r.StartedById).OfType<Guid>().ToHashSet(), cancellationToken);
        return [.. runs.Select(r => r.ToDto(me, r.StartedById is { } by && people.TryGetValue(by, out var person) ? person.DisplayName : null))];
    }

    /// <summary>
    /// Gives each item back the values the run replaced, except where they were changed again since. An item that refuses
    /// keeps its place in the run, so undoing it again tries only what's left.
    /// </summary>
    public async Task<CmdbResult<CiCommandRunResult>> UndoRunAsync(Guid runId, CancellationToken cancellationToken)
    {
        var (me, anyones) = await RunReachAsync(cancellationToken);
        var left = await BulkRunStore.FindLeftAsync(db, runId, me, anyones, timeProvider.GetUtcNow(), cancellationToken);
        if (left is null)
        {
            return CmdbError.Of(CmdbErrorKind.NotFound, "There's no such bulk update that you can undo.");
        }

        var results = new List<CiCommandItemResult>(left.Count);
        foreach (var changeId in left)
        {
            // Nothing of the last item may be saved with this one.
            db.ChangeTracker.Clear();
            var change = await db.Set<BulkRunChange>().SingleOrDefaultAsync(c => c.Id == changeId && c.UndoneAt == null, cancellationToken);
            if (change is null)
            {
                continue;
            }

            string? name = null;
            try
            {
                var item = await db.Items.Include(i => i.Sources).SingleOrDefaultAsync(i => i.Id == change.ItemId, cancellationToken);
                name = item?.Name;
                results.Add(item is null ? ItemResult(change.ItemId, null, CmdbError.NotFound) : await UndoAsync(item, change, me, cancellationToken));
            }
            catch (Exception ex) when (DatabaseErrors.IsFailure(ex))
            {
                // Earlier items are already saved, so report this one rather than hiding which ones changed.
                LogUndoItemFailed(logger, runId, change.ItemId, ex);
                results.Add(ItemResult(change.ItemId, name, CmdbError.Conflict("It couldn't be saved; try again.")));
            }
        }

        db.ChangeTracker.Clear();
        var result = RunResult(results, runId: null);
        LogUndone(logger, runId, result.Applied, result.Skipped);
        return result;
    }

    private async Task<CiCommandItemResult> UndoAsync(ConfigurationItem item, BulkRunChange change, Guid? me, CancellationToken cancellationToken)
    {
        // A refused edit has already changed the tracked item.
        var name = item.Name;
        if (await CheckOwnerAsync(item, cancellationToken) is { } forbidden)
        {
            return ItemResult(item.Id, name, forbidden);
        }

        var undo = FieldChanges.Undo(change.Before, change.After, ToRecord(item), together: []);
        if (undo.Patch.Count == 0 && undo.Note is { } changedSince)
        {
            return ItemResult(item.Id, name, CmdbError.Conflict(changedSince));
        }

        // Saved with the edit, so neither happens without the other.
        change.MarkUndone(me, timeProvider.GetUtcNow());
        if (undo.Patch.Count > 0)
        {
            var (patch, problem) = CiCommandPatch.Read(undo.Patch, withText: true);
            if (patch is null)
            {
                throw new InvalidOperationException($"Undoing a change to configuration item {item.Id} gives an invalid patch: {problem}");
            }

            if ((await ReplaceAsync(item, patch.ApplyTo(item), sent: null, ifMatch: null, bySync: false, cancellationToken)).Error is { } refused)
            {
                return ItemResult(item.Id, name, refused);
            }
        }

        // Someone already put the values back by hand, which leaves the mark.
        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return ItemResult(item.Id, item.Name, error: null) with { Reason = undo.Note };
    }

    /// <summary>Whose runs the caller can see and undo: their own, or everyone's.</summary>
    private async Task<(Guid? Me, bool Anyones)> RunReachAsync(CancellationToken cancellationToken) =>
        ((await currentPerson.GetAsync(cancellationToken))?.Id, (await currentCaller.GetAsync(cancellationToken)).Permissions.Has(CorePermissions.CmdbUndoAny));

    private void KeepForUndo(Guid runId, Guid itemId, JsonObject previous, JsonObject current) =>
        BulkRunStore.Record(db, runId, itemId, previous, current, UndoableFields, together: [], timeProvider.GetUtcNow());

    [LoggerMessage(EventId = 12057, Level = LogLevel.Information, Message = "Undid bulk run {RunId}: {Applied} configuration items put back, {Skipped} skipped")]
    private static partial void LogUndone(ILogger logger, Guid runId, int applied, int skipped);

    [LoggerMessage(EventId = 12058, Level = LogLevel.Warning, Message = "Undoing bulk run {RunId} couldn't save configuration item {ItemId}")]
    private static partial void LogUndoItemFailed(ILogger logger, Guid runId, Guid itemId, Exception exception);
}
