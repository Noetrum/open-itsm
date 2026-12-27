using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Contracts;

/// <summary>A work item as rules and automation conditions see it.</summary>
/// <param name="Record">
/// Core fields at the root (<c>id</c>, <c>number</c>, <c>typeKey</c>, <c>title</c>, <c>description</c>, <c>status</c>,
/// <c>stateCategory</c>, <c>priority</c>, <c>requesterId</c>, <c>assignmentGroupId</c>, <c>assigneeId</c>) and
/// extension fields under <c>ext</c>.
/// </param>
/// <param name="IsFulfilmentTask">A task of a catalog request, whose requester follows the request rather than each task.</param>
public sealed record WorkItemSnapshot(Guid Id, string TypeKey, Guid RequesterId, JsonObject Record, bool IsFulfilmentTask = false);

/// <summary>
/// Reads work items for background work in other modules (notifications, SLA). It ignores row-level scope, so
/// callers must not show what they read to anyone who couldn't read the item themselves.
/// </summary>
public interface IWorkItemReader
{
    Task<WorkItemSnapshot?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<NoteSnapshot?> GetNoteAsync(Guid noteId, CancellationToken cancellationToken);
}

/// <param name="Visibility"><c>Public</c> or <c>Internal</c>.</param>
/// <param name="AuthorId">The person who wrote it; null when automation did.</param>
public sealed record NoteSnapshot(Guid Id, Guid WorkItemId, string Body, string Visibility, Guid? AuthorId, string? AuthorRule);

/// <summary>A work item automation creates. The requester is copied from the item that triggered the rule.</summary>
public sealed record AutomationWorkItemRequest(
    string TypeKey,
    string Title,
    Guid RequesterId,
    string? Description = null,
    int? Priority = null,
    Guid? AssignmentGroupId = null,
    Guid? AssigneeId = null,
    JsonObject? Ext = null);

/// <summary>The outcome of a change automation asked for.</summary>
/// <param name="Errors">Why the change was rejected (validation, lifecycle, assignment); empty on success.</param>
/// <param name="IsConflict">Someone changed the item at the same moment; the change can be retried.</param>
public sealed record WorkItemCommandResult(Guid? WorkItemId, IReadOnlyList<string> Errors, bool IsConflict = false)
{
    public bool Succeeded => Errors.Count == 0 && !IsConflict;
}

/// <summary>
/// Work item changes on behalf of automation. These bypass the caller's row-level scope (automation acts for
/// the administrator who configured it), but every other check still applies: field validation, business
/// rules, lifecycle transitions and assignment validity. Changes are attributed to the automation rule and
/// the events they raise carry <paramref name="cause"/> so automation can detect loops.
/// </summary>
public interface IWorkItemAutomation : IWorkItemReader
{
    /// <summary>Applies a JSON Merge Patch (<c>title</c>, <c>description</c>, <c>priority</c>, <c>status</c>, <c>assignmentGroupId</c>, <c>assigneeId</c>, <c>ext</c>).</summary>
    Task<WorkItemCommandResult> UpdateAsync(Guid id, JsonObject patch, EventCause cause, CancellationToken cancellationToken);

    Task<WorkItemCommandResult> CreateAsync(AutomationWorkItemRequest request, EventCause cause, CancellationToken cancellationToken);

    /// <summary>Adds a note written by the rule. Notes don't change the item, so this never conflicts.</summary>
    /// <param name="noteId">
    /// The same id on every retry of the action (a UUIDv7). If a note with this id already exists the call succeeds
    /// without adding another, so a retry after a crash doesn't post the note twice.
    /// </param>
    /// <param name="visibility"><c>Public</c> (the requester sees it) or <c>Internal</c>.</param>
    Task<WorkItemCommandResult> AddNoteAsync(Guid id, Guid noteId, string body, string visibility, EventCause cause, CancellationToken cancellationToken);
}
