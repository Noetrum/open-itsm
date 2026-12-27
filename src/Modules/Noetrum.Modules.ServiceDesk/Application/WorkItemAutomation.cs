using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.Auditing;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>Work item changes requested by the Automation module (see <see cref="IWorkItemAutomation"/>).</summary>
internal sealed partial class WorkItemAutomation(
    ServiceDeskDbContext db,
    WorkItemService service,
    ILogger<WorkItemAutomation> logger) : IWorkItemAutomation
{
    public async Task<WorkItemSnapshot?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await db.WorkItems.AsNoTracking().SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
        if (item is null)
        {
            return null;
        }

        var isFulfilmentTask = item.CoreTypeKey == ApprovalGate.Task && await db.FulfilmentSteps.AnyAsync(s => s.TaskId == id, cancellationToken);
        return Snapshot(item) with { IsFulfilmentTask = isFulfilmentTask };
    }

    public async Task<NoteSnapshot?> GetNoteAsync(Guid noteId, CancellationToken cancellationToken)
    {
        var note = await db.Notes.AsNoTracking().SingleOrDefaultAsync(n => n.Id == noteId, cancellationToken);
        return note is null ? null : new NoteSnapshot(note.Id, note.WorkItemId, note.Body, note.Visibility.ToString(), note.AuthorId, note.AuthorRule);
    }

    public async Task<WorkItemCommandResult> UpdateAsync(Guid id, JsonObject patch, EventCause cause, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(cause);

        using var actorScope = AuditActorScope.Begin(AuditActor.Automation(cause.AutomationRule));
        try
        {
            db.ChangeTracker.Clear();
            var item = await db.WorkItems.SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
            if (item is null)
            {
                return new WorkItemCommandResult(null, ["Work item not found."]);
            }

            // Automation reads and writes in one go; a concurrent change between the two is reported as a conflict.
            var result = await service.UpdateCoreAsync(item, patch, item.Version, actor: null, cause, cancellationToken);
            LogUpdate(logger, id, cause.AutomationRule, result.Error?.Kind);
            return ToCommandResult(result, id);
        }
        finally
        {
            ForgetUnsavedChanges();
        }
    }

    public async Task<WorkItemCommandResult> CreateAsync(AutomationWorkItemRequest request, EventCause cause, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(cause);

        using var actorScope = AuditActorScope.Begin(AuditActor.Automation(cause.AutomationRule));
        try
        {
            db.ChangeTracker.Clear();
            var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            await service.ValidateRequesterAsync(request.RequesterId, me: Guid.Empty, errors, cancellationToken);

            // There is no person behind automation, so the requester is also recorded as the creator; the audit
            // trail names the automation rule as the actor.
            var result = await service.CreateCoreAsync(
                new WorkItemService.NewWorkItem(request.TypeKey, request.Title, request.Description, request.Priority, request.RequesterId, request.RequesterId,
                    request.AssignmentGroupId, request.AssigneeId, request.Ext),
                errors,
                cause,
                cancellationToken);
            LogCreate(logger, request.TypeKey, cause.AutomationRule, result.Error?.Kind);
            return ToCommandResult(result, result.Value?.Item.Id);
        }
        finally
        {
            ForgetUnsavedChanges();
        }
    }

    public async Task<WorkItemCommandResult> AddNoteAsync(Guid id, Guid noteId, string body, string visibility, EventCause cause, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cause);

        using var actorScope = AuditActorScope.Begin(AuditActor.Automation(cause.AutomationRule));
        try
        {
            db.ChangeTracker.Clear();
            var item = await db.WorkItems.AsNoTracking().SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
            if (item is null)
            {
                return new WorkItemCommandResult(null, ["Work item not found."]);
            }

            if (await db.Notes.AsNoTracking().AnyAsync(n => n.Id == noteId && n.WorkItemId == id, cancellationToken))
            {
                LogNoteRepeated(logger, id, cause.AutomationRule, noteId);
                return new WorkItemCommandResult(id, []);
            }

            if (visibility is not (nameof(NoteVisibility.Public) or nameof(NoteVisibility.Internal)))
            {
                return new WorkItemCommandResult(id, ["visibility: Visibility must be Public or Internal."]);
            }

            var parsed = Enum.Parse<NoteVisibility>(visibility);
            var result = await service.AddNoteCoreAsync(item, body, parsed, cause.AutomationRule, cause, cancellationToken, noteId);
            LogNote(logger, id, cause.AutomationRule, parsed, result.Error?.Kind);
            return ToCommandResult(result, id);
        }
        finally
        {
            ForgetUnsavedChanges();
        }
    }

    /// <summary>
    /// The outbox runs a whole batch in one scope, so this context outlives a single change. A rejected change
    /// leaves modified entities (and queued events) tracked; dropping them keeps a later save in the same scope
    /// from persisting them, and keeps stale copies from shadowing fresh reads.
    /// </summary>
    private void ForgetUnsavedChanges() => db.ChangeTracker.Clear();

    internal static WorkItemSnapshot Snapshot(WorkItem item)
    {
        var record = WorkItemService.ToRecord(item);
        record["id"] = item.Id.ToString();
        record["number"] = WorkItem.FormatNumber(item.CoreTypeKey, item.Number);
        record["coreTypeKey"] = item.CoreTypeKey;
        return new WorkItemSnapshot(item.Id, item.TypeKey, item.RequesterId, record);
    }

    private static WorkItemCommandResult ToCommandResult<T>(WorkItemResult<T> result, Guid? id) =>
        result.Error switch
        {
            null => new WorkItemCommandResult(id, []),
            { Kind: WorkItemErrorKind.PreconditionFailed } => new WorkItemCommandResult(id, [], IsConflict: true),
            var error => new WorkItemCommandResult(id, [.. error.Errors.SelectMany(e => e.Value.Select(m => e.Key.Length == 0 ? m : $"{e.Key}: {m}"))]),
        };

    [LoggerMessage(EventId = 4010, Level = LogLevel.Information, Message = "Automation rule {RuleKey} updated work item {WorkItemId} (error: {ErrorKind})")]
    private static partial void LogUpdate(ILogger logger, Guid workItemId, string ruleKey, WorkItemErrorKind? errorKind);

    [LoggerMessage(EventId = 4011, Level = LogLevel.Information, Message = "Automation rule {RuleKey} created a {TypeKey} work item (error: {ErrorKind})")]
    private static partial void LogCreate(ILogger logger, string? typeKey, string ruleKey, WorkItemErrorKind? errorKind);

    [LoggerMessage(EventId = 4013, Level = LogLevel.Information, Message = "Automation rule {RuleKey} already added note {NoteId} to work item {WorkItemId}; not adding it again")]
    private static partial void LogNoteRepeated(ILogger logger, Guid workItemId, string ruleKey, Guid noteId);

    [LoggerMessage(EventId = 4012, Level = LogLevel.Information, Message = "Automation rule {RuleKey} added a {Visibility} note to work item {WorkItemId} (error: {ErrorKind})")]
    private static partial void LogNote(ILogger logger, Guid workItemId, string ruleKey, NoteVisibility visibility, WorkItemErrorKind? errorKind);
}
