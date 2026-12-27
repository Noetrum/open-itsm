using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.Auditing;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Moves a catalog request's fulfilment along: opens the next step's task once the request is approved and the steps
/// before it are done, and cancels what's left when the request ends early. It compares the steps with the request
/// and tasks as they are now, so running it again, late or twice changes nothing.
/// </summary>
internal sealed partial class FulfilmentService(ServiceDeskDbContext db, WorkItemService workItems, TimeProvider timeProvider, ILogger<FulfilmentService> logger)
{
    /// <summary>Who the audit trail and timeline name. The hyphen keeps it apart from automation rules' keys.</summary>
    public static readonly EventCause Cause = new("catalog-fulfilment", 0);

    /// <summary>The request whose fulfilment the item is part of, as the request itself or as one of its tasks.</summary>
    public async Task<Guid?> RequestOfAsync(Guid workItemId, CancellationToken cancellationToken) =>
        await db.FulfilmentSteps.AsNoTracking()
            .Where(s => s.WorkItemId == workItemId || s.TaskId == workItemId)
            .Select(s => (Guid?)s.WorkItemId)
            .FirstOrDefaultAsync(cancellationToken);

    /// <exception cref="DbUpdateConcurrencyException">Something changed at the same moment; run it again.</exception>
    public async Task AdvanceAsync(Guid requestId, CancellationToken cancellationToken)
    {
        using var actor = AuditActorScope.Begin(AuditActor.Automation(Cause.AutomationRule));
        db.ChangeTracker.Clear();
        try
        {
            var steps = await db.FulfilmentSteps.Where(s => s.WorkItemId == requestId).OrderBy(s => s.Position).ToListAsync(cancellationToken);
            var request = steps.Count == 0 ? null : await db.WorkItems.AsNoTracking().SingleOrDefaultAsync(w => w.Id == requestId, cancellationToken);
            if (request is null)
            {
                return;
            }

            var taskIds = steps.Select(s => s.TaskId).OfType<Guid>().ToList();
            var tasks = await db.WorkItems.Where(w => taskIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, cancellationToken);
            if (IsFinished(request))
            {
                await EndAsync(requestId, steps, tasks, cancellationToken);
            }
            else
            {
                await ContinueAsync(request, steps, tasks, cancellationToken);
            }
        }
        finally
        {
            // The outbox runs a batch in one scope; nothing unsaved may leak into the next message.
            db.ChangeTracker.Clear();
        }
    }

    private static bool IsFinished(WorkItem item) => item.StateCategory is StateCategory.Resolved or StateCategory.Closed;

    private async Task EndAsync(Guid requestId, List<FulfilmentStep> steps, Dictionary<Guid, WorkItem> tasks, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var cancelled = 0;
        foreach (var step in steps.Where(s => s.Status is FulfilmentStepStatus.Waiting or FulfilmentStepStatus.Open))
        {
            var task = step.TaskId is { } id ? tasks.GetValueOrDefault(id) : null;
            if (task is not null && IsFinished(task))
            {
                step.Complete(task.ResolvedAt ?? now);
                continue;
            }

            step.Cancel(now);
            cancelled++;
            if (task is not null)
            {
                await workItems.CloseWithRequestAsync(task, Cause, cancellationToken);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        if (cancelled > 0)
        {
            LogCancelled(logger, requestId, cancelled);
        }
    }

    private async Task ContinueAsync(WorkItem request, List<FulfilmentStep> steps, Dictionary<Guid, WorkItem> tasks, CancellationToken cancellationToken)
    {
        var finishedNow = false;
        foreach (var step in steps)
        {
            if (step.Status == FulfilmentStepStatus.Cancelled)
            {
                step.Resume();
            }

            var done = step.TaskId is { } id && (!tasks.TryGetValue(id, out var task) || IsFinished(task));
            if (done && step.CompletedAt is null)
            {
                step.Complete(timeProvider.GetUtcNow());
                finishedNow = true;
            }
            else if (!done && step.CompletedAt is not null)
            {
                step.Reopen();
            }
        }

        var next = steps.Find(s => s.Status == FulfilmentStepStatus.Waiting);
        if (next is null && finishedNow && steps.TrueForAll(s => s.Status == FulfilmentStepStatus.Done))
        {
            // Saves the steps too, so the note is added once.
            await workItems.AddNoteCoreAsync(request, "All fulfilment tasks are done. Resolve the request when nothing else is left.", NoteVisibility.Internal, Cause.AutomationRule, Cause, cancellationToken);
            LogFinished(logger, request.Id, steps.Count);
            return;
        }

        if (next is null || steps.Exists(s => s.Status == FulfilmentStepStatus.Open) || !await MayStartAsync(request.Id, cancellationToken))
        {
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        await StartAsync(request, next, cancellationToken);
    }

    /// <summary>Whether the request needs no approval or has it now; editing what was approved takes it away again.</summary>
    private async Task<bool> MayStartAsync(Guid requestId, CancellationToken cancellationToken) =>
        await ApprovalGate.RequestPolicyIdAsync(db, requestId, cancellationToken) is not { } policyId
        || await ApprovalGate.IsRequestApprovedAsync(db, requestId, policyId, cancellationToken);

    private async Task StartAsync(WorkItem request, FulfilmentStep step, CancellationToken cancellationToken)
    {
        // Like other work automation creates, the task has the request's requester as its creator too.
        var title = $"{step.Title} ({WorkItem.FormatNumber(request.CoreTypeKey, request.Number)})";
        var created = await workItems.CreateCoreAsync(
            new WorkItemService.NewWorkItem(ApprovalGate.Task, title, step.Description, request.Priority, request.RequesterId, request.RequesterId, step.AssignmentGroupId, AssigneeId: null, Ext: null)
            {
                FulfilmentStep = step,
            },
            [], Cause, cancellationToken);
        if (created.Value is { } task)
        {
            LogStarted(logger, request.Id, step.Position, task.Item.Id);
            return;
        }

        // A deleted team or a rule on tasks, say. Retrying by itself wouldn't help, so the request's page shows it.
        var problem = string.Join(" ", created.Error?.Errors.Values.SelectMany(m => m) ?? []);
        step.Fail(problem);
        await db.SaveChangesAsync(cancellationToken);
        LogFailed(logger, request.Id, step.Position, problem);
    }

    [LoggerMessage(EventId = 4380, Level = LogLevel.Information, Message = "Fulfilment of request {WorkItemId}: step {Position} started as task {TaskId}")]
    private static partial void LogStarted(ILogger logger, Guid workItemId, int position, Guid taskId);

    [LoggerMessage(EventId = 4381, Level = LogLevel.Warning, Message = "Fulfilment of request {WorkItemId}: the task of step {Position} couldn't be created: {Problem}")]
    private static partial void LogFailed(ILogger logger, Guid workItemId, int position, string problem);

    [LoggerMessage(EventId = 4382, Level = LogLevel.Information, Message = "Fulfilment of request {WorkItemId}: all {Count} steps are done")]
    private static partial void LogFinished(ILogger logger, Guid workItemId, int count);

    [LoggerMessage(EventId = 4383, Level = LogLevel.Information, Message = "Fulfilment of request {WorkItemId}: the request ended, {Count} steps cancelled")]
    private static partial void LogCancelled(ILogger logger, Guid workItemId, int count);
}

/// <summary>
/// Advances fulfilment when a request or one of its tasks changes. Edits count too, so a step whose task couldn't be
/// created is tried again when the request is next saved.
/// </summary>
internal sealed partial class FulfilmentOutboxHandler(FulfilmentService fulfilment, ILogger<FulfilmentOutboxHandler> logger) : IOutboxHandler
{
    public bool CanHandle(string eventType) =>
        eventType is WorkItemEvents.Created or WorkItemEvents.Updated or WorkItemEvents.StateChanged or WorkItemEvents.ApprovalCompleted;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!TryReadId(message.Payload, out var id))
        {
            LogUnreadable(logger, message.Id, message.Type);
            return;
        }

        if (await fulfilment.RequestOfAsync(id, cancellationToken) is { } requestId)
        {
            await fulfilment.AdvanceAsync(requestId, cancellationToken);
        }
    }

    private static bool TryReadId(string payload, out Guid id)
    {
        id = Guid.Empty;
        try
        {
            return JsonNode.Parse(payload) is JsonObject o && o["id"] is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out id);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    [LoggerMessage(EventId = 4384, Level = LogLevel.Warning, Message = "Fulfilment skipped event {EventId} ({EventType}): its payload couldn't be read")]
    private static partial void LogUnreadable(ILogger logger, Guid eventId, string eventType);
}
