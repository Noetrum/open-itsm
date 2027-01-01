using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;
using Noetrum.Persistence.BulkRuns;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>Commands as edits by the caller. <see cref="WorkItemCommandRunner"/> has checked that they may run the command.</summary>
public sealed partial class WorkItemService
{
    internal async Task<WorkItemResult<VersionedWorkItem>> RunCommandAsync(
        Guid id, WorkItemCommand command, IReadOnlyList<string> typeKeys, string? note, string? ifMatch, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var item = await FindReadableAsync(actor, id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return WorkItemError.PreconditionRequired;
        }

        if (!EntityTag.TryParse(ifMatch, out var expectedVersion) || expectedVersion != item.Version)
        {
            LogConflict(logger, id);
            return WorkItemError.PreconditionFailed;
        }

        return await ApplyCommandAsync(item, command, typeKeys, note, actor, runId: null, cancellationToken);
    }

    /// <summary>What the command could be run on among the chosen items, without changing anything.</summary>
    internal async Task<WorkItemResult<WorkItemCommandPreview>> PreviewCommandAsync(
        IReadOnlyList<string> typeKeys, PreviewWorkItemCommandRequest request, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var (chosen, invalid) = await QueryAsync(actor, new WorkItemQuery(null, null, null, null, null, request.Filter, request.Q), cancellationToken);
        if (chosen is null)
        {
            return invalid!;
        }

        var ids = request.WorkItemIds?.Distinct().ToList();
        if (ids is not null)
        {
            chosen = chosen.Where(w => ids.Contains(w.Id));
        }

        var max = await settings.GetAsync(ServiceDeskSettings.MaxCommandItems, cancellationToken);
        var types = typeKeys.ToList();
        var ofType = chosen.Where(w => types.Contains(w.TypeKey));
        var targets = await ofType
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsUpdate))
            .OrderByDescending(w => w.Id)
            .Select(w => new { w.Id, w.CoreTypeKey, w.Number, w.Title })
            .Take(max + 1)
            .ToListAsync(cancellationToken);
        if (targets.Count > max)
        {
            return WorkItemError.Invalid("filter", $"This would change more than {max} work items. Narrow the search, or choose some of them.");
        }

        var readable = await chosen.CountAsync(cancellationToken);
        var readableOfType = await ofType.CountAsync(cancellationToken);

        // Ids the caller can't read count as ones they can't change; which of the two it was isn't revealed.
        var total = ids?.Count ?? readable;
        var otherType = readable - readableOfType;
        return new WorkItemCommandPreview(
            total,
            [.. targets.Select(t => new WorkItemCommandTarget(t.Id, WorkItem.FormatNumber(t.CoreTypeKey, t.Number), t.Title))],
            otherType,
            Math.Max(0, total - otherType - targets.Count));
    }

    /// <summary>
    /// Runs the command on each item by itself, so one that's refused doesn't hold back the others. An item is changed
    /// as it is now: nobody reviewed each one, so there's no earlier version to compare with.
    /// </summary>
    internal async Task<WorkItemResult<WorkItemCommandRunResult>> RunCommandOnManyAsync(
        WorkItemCommand command, IReadOnlyList<string> typeKeys, IReadOnlyList<Guid> ids, string? note, CancellationToken cancellationToken)
    {
        // A bad note would fail on every item, so say it once.
        if (CheckCommandNote(command, note) is { } badNote)
        {
            return badNote;
        }

        var actor = await GetActorAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var undoable = command.Patch.Count == 0 ? null : await BulkRunStore.StartAsync(db, command.Name, actor.PersonId, now, cancellationToken);
        var results = new List<WorkItemCommandItemResult>(ids.Count);
        foreach (var id in ids)
        {
            // Nothing of the last item may be saved with this one.
            db.ChangeTracker.Clear();
            string? number = null;
            WorkItemError? error;
            try
            {
                var item = await FindReadableAsync(actor, id, cancellationToken);
                number = item is null ? null : WorkItem.FormatNumber(item.CoreTypeKey, item.Number);
                error = item is null ? WorkItemError.NotFound : (await ApplyCommandAsync(item, command, typeKeys, note, actor, undoable?.Id, cancellationToken)).Error;
            }
            catch (Exception ex) when (DatabaseErrors.IsFailure(ex))
            {
                // Earlier items are already saved, so report this one rather than hiding which ones changed.
                LogCommandItemFailed(logger, command.Key, id, ex);
                error = WorkItemError.Conflict("It couldn't be saved; try again.");
            }

            results.Add(ItemResult(id, number, error));
        }

        db.ChangeTracker.Clear();
        return RunResult(results, undoable is null ? null : await BulkRunStore.FinishAsync(db, undoable.Id, cancellationToken));
    }

    private static WorkItemCommandItemResult ItemResult(Guid id, string? number, WorkItemError? error) =>
        new(id, number, error is null ? WorkItemCommandOutcome.Applied : WorkItemCommandOutcome.Skipped, error is null ? null : string.Join(" ", error.Errors.Values.SelectMany(m => m)));

    private static WorkItemCommandRunResult RunResult(List<WorkItemCommandItemResult> results, Guid? runId)
    {
        var applied = results.Count(r => r.Outcome == WorkItemCommandOutcome.Applied);
        return new WorkItemCommandRunResult(applied, results.Count - applied, results, runId);
    }

    private Task<WorkItem?> FindReadableAsync(Actor actor, Guid id, CancellationToken cancellationToken) =>
        db.WorkItems.Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead)).SingleOrDefaultAsync(w => w.Id == id, cancellationToken);

    private static WorkItemError? CheckCommandNote(WorkItemCommand command, string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            return command.Patch.Count == 0 ? WorkItemError.Invalid("note", "This command only adds a note, so write one.") : null;
        }

        if (command.NoteTemplate is null)
        {
            return WorkItemError.Invalid("note", "This command doesn't take a note.");
        }

        return note.Trim().Length > Note.BodyMaxLength ? WorkItemError.Invalid("note", $"Notes can be at most {Note.BodyMaxLength} characters.") : null;
    }

    /// <summary>
    /// The edit and its note in one save, so neither happens without the other. The note needs the caller's access to
    /// the item as it was before the edit, which may hand it to another group.
    /// </summary>
    /// <param name="runId">The run to keep the change in, so it can be undone.</param>
    private async Task<WorkItemResult<VersionedWorkItem>> ApplyCommandAsync(
        WorkItem item, WorkItemCommand command, IReadOnlyList<string> typeKeys, string? note, Actor actor, Guid? runId, CancellationToken cancellationToken)
    {
        if (!typeKeys.Contains(item.TypeKey))
        {
            return WorkItemError.Invalid("typeKey", "This command isn't for this type of work item.");
        }

        if (!WorkItemAccess.Allows(actor, CorePermissions.WorkItemsUpdate, item))
        {
            LogDenied(logger, "command", item.Id);
            return WorkItemError.Forbidden("You may view this work item but not change it.");
        }

        if (CheckCommandNote(command, note) is { } badNote)
        {
            return badNote;
        }

        Note? added = null;
        if (!string.IsNullOrWhiteSpace(note))
        {
            if (actor.PersonId is not { } me || !WorkItemAccess.Allows(actor, CorePermissions.WorkItemsComment, item))
            {
                LogDenied(logger, "comment", item.Id);
                return WorkItemError.Forbidden("You may not add notes to this work item. Clear the note to run the command without it.");
            }

            if (command.NoteVisibility == NoteVisibility.Internal && !WorkItemAccess.Allows(actor, CorePermissions.WorkItemsReadInternal, item))
            {
                LogDenied(logger, "internal_note", item.Id);
                return WorkItemError.Forbidden("Internal notes need workitems.read_internal on this work item.");
            }

            var now = timeProvider.GetUtcNow();
            added = Note.ByPerson(OrderedIds.Next(now), item.Id, note.Trim(), command.NoteVisibility, me, now);
            db.Notes.Add(added);
            db.EnqueueEvent(WorkItemEvents.NoteAdded,
                new WorkItemEvents.NoteAddedPayload(item.Id, added.Id, item.TypeKey, added.Visibility.ToString(), me, null), now);
        }

        var extras = runId is { } run ? new EditExtras((previous, current) => KeepForUndo(run, item.Id, previous, current)) : EditExtras.None;
        var result = await UpdateCoreAsync(item, (JsonObject)command.Patch.DeepClone(), item.Version, actor, cause: null, extras, cancellationToken);
        if (result.Error is not null)
        {
            db.ChangeTracker.Clear();
            return result;
        }

        // An edit that changes nothing isn't saved, which leaves the note.
        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        if (added is not null)
        {
            LogNoteAdded(logger, item.Id, added.Id, added.Visibility);
        }

        return result;
    }

    [LoggerMessage(EventId = 4008, Level = LogLevel.Warning, Message = "Command {Key} couldn't save work item {WorkItemId}")]
    private static partial void LogCommandItemFailed(ILogger logger, string key, Guid workItemId, Exception exception);
}
