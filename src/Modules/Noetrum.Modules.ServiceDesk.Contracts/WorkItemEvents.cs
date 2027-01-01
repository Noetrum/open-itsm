using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Contracts;

/// <summary>
/// Public event catalog for work items. Payloads carry ids and field names, not record content.
/// <c>cause</c> is set when automation made the change (see <see cref="EventCause"/>).
/// </summary>
public static class WorkItemEvents
{
    public const string Created = "workitem.created";
    public const string Updated = "workitem.updated";
    public const string StateChanged = "workitem.state_changed";
    public const string NoteAdded = "workitem.note_added";
    public const string AttachmentAdded = "workitem.attachment_added";
    /// <summary>Someone was added as a watcher by another person. Internal: not offered to integrations.</summary>
    public const string WatcherAdded = "workitem.watcher_added";

    /// <summary>A live chat ended. Internal: not offered to integrations.</summary>
    public const string ChatEnded = "workitem.chat_ended";

    public const string ApprovalRequested = "workitem.approval_requested";
    public const string ApprovalDecided = "workitem.approval_decided";
    public const string ApprovalCompleted = "workitem.approval_completed";

    /// <summary>A stage has waited long for a decision; its approvers are reminded. Internal: not offered to integrations.</summary>
    public const string ApprovalReminder = "workitem.approval_reminder";

    /// <summary>Events about the item's own fields, which automation rules can trigger on.</summary>
    public static IReadOnlyList<string> All { get; } = [Created, Updated, StateChanged];

    /// <param name="ActorId">The person (or integration's person record) who made the change; null for automation and older events.</param>
    /// <param name="StateCategory">The state category of the item's initial status; null in events recorded before it was added.</param>
    public sealed record CreatedPayload(Guid Id, string TypeKey, string CoreTypeKey, EventCause? Cause = null, Guid? ActorId = null, string? StateCategory = null);

    /// <param name="ActorId">The person (or integration's person record) who made the change; null for automation and older events.</param>
    public sealed record UpdatedPayload(Guid Id, string TypeKey, IReadOnlyList<string> ChangedFields, EventCause? Cause = null, Guid? ActorId = null);

    /// <param name="Id">The work item.</param>
    /// <param name="Visibility"><c>Public</c> or <c>Internal</c>.</param>
    /// <param name="AuthorId">The person who wrote it; null when automation did.</param>
    /// <param name="ChatId">The live chat it was a message in, if any. People hear about a chat once, when it ends.</param>
    public sealed record NoteAddedPayload(Guid Id, Guid NoteId, string TypeKey, string Visibility, Guid? AuthorId, EventCause? Cause = null, Guid? ChatId = null);

    /// <param name="Id">The work item.</param>
    /// <param name="Reason">Why: <c>Finished</c>, <c>Unanswered</c>, <c>RequesterLeft</c> or <c>TicketClosed</c>.</param>
    /// <param name="UnseenByRequester">The requester hasn't seen all the team's messages.</param>
    /// <param name="UnseenByTeam">Nobody of the team has seen all the requester's messages.</param>
    /// <param name="ActorId">Who ended it; null when nobody did.</param>
    public sealed record ChatEndedPayload(Guid Id, Guid ChatId, string TypeKey, string Reason, bool UnseenByRequester, bool UnseenByTeam, Guid? ActorId);

    /// <param name="Id">The work item.</param>
    /// <param name="Visibility"><c>Public</c> or <c>Internal</c>.</param>
    /// <param name="ActorId">The person (or integration's person record) who added the file.</param>
    /// <param name="WithMessage">It came with an email, whose note is announced already.</param>
    public sealed record AttachmentAddedPayload(Guid Id, Guid AttachmentId, string TypeKey, string Visibility, Guid ActorId, bool WithMessage = false);

    /// <param name="Id">The work item.</param>
    /// <param name="PersonId">The new watcher.</param>
    /// <param name="ActorId">Who added them.</param>
    public sealed record WatcherAddedPayload(Guid Id, Guid PersonId, Guid ActorId);

    /// <param name="TypeKey">Null only in events recorded before it was added.</param>
    /// <param name="ActorId">The person (or integration's person record) who made the change; null for automation and older events.</param>
    public sealed record StateChangedPayload(Guid Id, string FromStatus, string ToStatus, string StateCategory, EventCause? Cause = null, string? TypeKey = null, Guid? ActorId = null);

    /// <param name="Id">The work item.</param>
    /// <param name="Status">The approval's status after the event: <c>Pending</c>, <c>Approved</c>, <c>Rejected</c> or <c>Cancelled</c>.</param>
    /// <param name="Stage">The stage awaiting a decision after the event (or the one that rejected it).</param>
    /// <param name="ApproverIds">Who can decide that stage now; empty once the approval is complete.</param>
    /// <param name="RequestedById">Who asked for the approval.</param>
    public sealed record ApprovalPayload(Guid Id, Guid ApprovalId, string TypeKey, string Status, int Stage, IReadOnlyList<Guid> ApproverIds, Guid? ActorId, Guid? RequestedById = null);
}
