using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>A catalog request's fulfilment, read from the request or from any of its tasks.</summary>
/// <param name="Request">Null when the work item isn't part of any fulfilment.</param>
public sealed record FulfilmentDto(FulfilmentRequestDto? Request, IReadOnlyList<FulfilmentStepDto> Steps);

/// <summary>What was asked for. Reading one of the tasks is enough to see it: the people doing them need it.</summary>
/// <param name="CanRead">Whether the caller can open the request itself.</param>
public sealed record FulfilmentRequestDto(
    Guid Id, string Number, string Title, bool CanRead, PersonRefDto Requester, PersonRefDto? RequestedFor, string? BusinessJustification, CatalogRequestDto CatalogRequest);

/// <param name="Position">1 for the first step.</param>
/// <param name="Task">The step's task, when it has one the caller can read.</param>
/// <param name="Problem">Why its task couldn't be created. It's tried again when the request is next saved.</param>
public sealed record FulfilmentStepDto(
    int Position, string Title, string? Description, GroupRefDto? AssignmentGroup, FulfilmentStepStatus Status, FulfilmentTaskDto? Task, string? Problem,
    DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt);

public sealed record FulfilmentTaskDto(Guid Id, string Number, string StatusLabel, StateCategory StateCategory, PersonRefDto? Assignee);

/// <summary>Fulfilment of catalog requests (see <see cref="FulfilmentService"/>).</summary>
public sealed partial class WorkItemService
{
    public async Task<WorkItemResult<FulfilmentDto>> GetFulfilmentAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var readable = db.WorkItems.AsNoTracking().Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead));
        if (!await readable.AnyAsync(w => w.Id == id, cancellationToken))
        {
            return WorkItemError.NotFound;
        }

        var requestId = await db.FulfilmentSteps.AsNoTracking().Where(s => s.WorkItemId == id || s.TaskId == id).Select(s => (Guid?)s.WorkItemId).FirstOrDefaultAsync(cancellationToken);
        if (requestId is null)
        {
            return new FulfilmentDto(null, []);
        }

        var request = await db.WorkItems.AsNoTracking().SingleAsync(w => w.Id == requestId, cancellationToken);
        var catalog = await db.CatalogRequests.AsNoTracking().SingleAsync(r => r.WorkItemId == requestId, cancellationToken);
        var steps = await db.FulfilmentSteps.AsNoTracking().Where(s => s.WorkItemId == requestId).OrderBy(s => s.Position).ToListAsync(cancellationToken);
        var taskIds = steps.Select(s => s.TaskId).OfType<Guid>().ToList();
        var tasks = (await ToDtosAsync(await readable.Where(w => taskIds.Contains(w.Id)).ToListAsync(cancellationToken), cancellationToken)).ToDictionary(t => t.Id);
        var groups = await directory.GetGroupsAsync([.. steps.Select(s => s.AssignmentGroupId).OfType<Guid>().Distinct()], cancellationToken);
        var shown = (await ToDtosAsync([request], cancellationToken))[0];

        return new FulfilmentDto(
            new FulfilmentRequestDto(
                shown.Id, shown.Number, shown.Title, WorkItemAccess.Allows(actor, CorePermissions.WorkItemsRead, request), shown.Requester, shown.Itil.RequestedFor,
                request.BusinessJustification, CatalogRequestDto.From(catalog)),
            [.. steps.Select(s => new FulfilmentStepDto(
                s.Position, s.Title, s.Description,
                s.AssignmentGroupId is not { } g ? null : groups.TryGetValue(g, out var info) ? new GroupRefDto(g, info.Key, info.Name) : new GroupRefDto(g, "unknown", "Unknown group"),
                s.Status,
                s.TaskId is { } taskId && tasks.TryGetValue(taskId, out var t) ? new FulfilmentTaskDto(t.Id, t.Number, t.StatusLabel, t.StateCategory, t.Assignee) : null,
                s.Problem, s.StartedAt, s.CompletedAt))]);
    }

    /// <summary>
    /// Closes a task because its request ended. The lifecycle may offer no direct way there from where the task is, and
    /// nobody is left to walk it through, so this goes straight to a closed status. The caller saves.
    /// </summary>
    internal async Task CloseWithRequestAsync(WorkItem task, EventCause cause, CancellationToken cancellationToken)
    {
        var statuses = (await schemas.GetLifecycleAsync(task.TypeKey, cancellationToken))?.Statuses.Where(s => s.IsActive).ToList() ?? [];
        var target = statuses.Find(s => s.Category == StateCategory.Closed) ?? statuses.Find(s => s.Category == StateCategory.Resolved);
        if (target is null)
        {
            LogNoLifecycle(logger, task.TypeKey);
            return;
        }

        var now = timeProvider.GetUtcNow();
        var from = task.Status;
        task.SetStatus(target.Key, target.Category, now);
        task.Touch(now);
        db.EnqueueEvent(WorkItemEvents.Updated, new WorkItemEvents.UpdatedPayload(task.Id, task.TypeKey, ["status", "stateCategory", "resolvedAt", "closedAt"], cause), now);
        db.EnqueueEvent(WorkItemEvents.StateChanged, new WorkItemEvents.StateChangedPayload(task.Id, from, target.Key, target.Category.ToString(), cause, task.TypeKey), now);
    }
}
