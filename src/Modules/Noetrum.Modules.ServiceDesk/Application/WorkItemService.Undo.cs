using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;
using Noetrum.Persistence.BulkRuns;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>Undoing bulk updates and commands run on many items, each item as an edit by the caller.</summary>
public sealed partial class WorkItemService
{
    private static readonly string[] Assignment = ["assignmentGroupId", "assigneeId"];

    public async Task<IReadOnlyList<BulkRunDto>> ListRunsAsync(CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var runs = await BulkRunStore.ListAsync(db, actor.PersonId, actor.Permissions.Has(CorePermissions.WorkItemsUndoAny), timeProvider.GetUtcNow(), cancellationToken);
        var people = await directory.GetPeopleAsync(runs.Select(r => r.StartedById).OfType<Guid>().ToHashSet(), cancellationToken);
        return [.. runs.Select(r => r.ToDto(actor.PersonId, r.StartedById is { } by && people.TryGetValue(by, out var person) ? person.DisplayName : null))];
    }

    /// <summary>
    /// Gives each item back the values the run replaced, except where they were changed again since. An item that refuses
    /// keeps its place in the run, so undoing it again tries only what's left.
    /// </summary>
    public async Task<WorkItemResult<WorkItemCommandRunResult>> UndoRunAsync(Guid runId, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var left = await BulkRunStore.FindLeftAsync(
            db, runId, actor.PersonId, actor.Permissions.Has(CorePermissions.WorkItemsUndoAny), timeProvider.GetUtcNow(), cancellationToken);
        if (left is null)
        {
            return WorkItemError.Missing("There's no such bulk update that you can undo.");
        }

        var results = new List<WorkItemCommandItemResult>(left.Count);
        foreach (var changeId in left)
        {
            // Nothing of the last item may be saved with this one.
            db.ChangeTracker.Clear();
            var change = await db.Set<BulkRunChange>().SingleOrDefaultAsync(c => c.Id == changeId && c.UndoneAt == null, cancellationToken);
            if (change is null)
            {
                continue;
            }

            string? number = null;
            try
            {
                var item = await FindReadableAsync(actor, change.ItemId, cancellationToken);
                number = item is null ? null : WorkItem.FormatNumber(item.CoreTypeKey, item.Number);
                results.Add(item is null ? ItemResult(change.ItemId, null, WorkItemError.NotFound) : await UndoAsync(item, number, change, actor, cancellationToken));
            }
            catch (Exception ex) when (DatabaseErrors.IsFailure(ex))
            {
                // Earlier items are already saved, so report this one rather than hiding which ones changed.
                LogUndoItemFailed(logger, runId, change.ItemId, ex);
                results.Add(ItemResult(change.ItemId, number, WorkItemError.Conflict("It couldn't be saved; try again.")));
            }
        }

        db.ChangeTracker.Clear();
        var result = RunResult(results, runId: null);
        LogUndone(logger, runId, result.Applied, result.Skipped);
        return result;
    }

    private async Task<WorkItemCommandItemResult> UndoAsync(WorkItem item, string? number, BulkRunChange change, Actor actor, CancellationToken cancellationToken)
    {
        if (!WorkItemAccess.Allows(actor, CorePermissions.WorkItemsUpdate, item))
        {
            LogDenied(logger, "undo", item.Id);
            return ItemResult(item.Id, number, WorkItemError.Forbidden("You may view this work item but not change it."));
        }

        var undo = FieldChanges.Undo(change.Before, change.After, ToRecord(item), Assignment);
        if (undo.Patch.Count == 0 && undo.Note is { } changedSince)
        {
            return ItemResult(item.Id, number, WorkItemError.Conflict(changedSince));
        }

        // Saved with the edit, so neither happens without the other.
        change.MarkUndone(actor.PersonId, timeProvider.GetUtcNow());
        if (undo.Patch.Count > 0
            && (await UpdateCoreAsync(item, undo.Patch, item.Version, actor, cause: null, new EditExtras(AssignAutomatically: false), cancellationToken)).Error is { } refused)
        {
            return ItemResult(item.Id, number, refused);
        }

        // Someone already put the values back by hand, which leaves the mark.
        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return ItemResult(item.Id, number, error: null) with { Reason = undo.Note };
    }

    private void KeepForUndo(Guid runId, Guid itemId, JsonObject previous, JsonObject current) =>
        BulkRunStore.Record(db, runId, itemId, previous, current, PatchableFields, Assignment, timeProvider.GetUtcNow());

    [LoggerMessage(EventId = 4014, Level = LogLevel.Information, Message = "Undid bulk run {RunId}: {Applied} work items put back, {Skipped} skipped")]
    private static partial void LogUndone(ILogger logger, Guid runId, int applied, int skipped);

    [LoggerMessage(EventId = 4015, Level = LogLevel.Warning, Message = "Undoing bulk run {RunId} couldn't save work item {WorkItemId}")]
    private static partial void LogUndoItemFailed(ILogger logger, Guid runId, Guid workItemId, Exception exception);
}
