using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.Sla.Contracts;

namespace Noetrum.Modules.Notifications.Application;

internal sealed record ItemFacts(Guid Id, string Number, string Title, Guid RequesterId, Guid? AssigneeId, Guid? GroupId, bool IsFulfilmentTask = false);

/// <param name="IsPublic">Public notes reach the requester; internal ones never do.</param>
/// <param name="InChat">It's a message of a live chat, which people hear about when that ends.</param>
internal sealed record NoteFacts(Guid Id, bool IsPublic, Guid? AuthorId, string Body, bool InChat = false);

/// <param name="ActorId">Who caused the event; they aren't notified about their own action.</param>
/// <param name="StateCategory">The new state category, for state changes.</param>
/// <param name="SlaTimer">For SLA events: <c>Response</c> or <c>Resolution</c>.</param>
/// <param name="Automation">For an automation rule's Notify action: who to tell and what to say.</param>
internal sealed record EventFacts(string Type, Guid? ActorId, IReadOnlyList<string> ChangedFields, string? StateCategory, NoteFacts? Note, string? SlaTimer = null,
    AutomationNotice? Automation = null, ApprovalFacts? Approval = null, FileFacts? File = null, Guid? NewWatcherId = null, ChatFacts? Chat = null);

/// <param name="Reason">Why it ended.</param>
internal sealed record ChatFacts(string Reason, bool UnseenByRequester, bool UnseenByTeam);

/// <param name="Status">The approval's status after the event.</param>
/// <param name="ApproverIds">Who can decide the stage now open.</param>
internal sealed record ApprovalFacts(string Status, IReadOnlyList<Guid> ApproverIds, Guid? RequestedById);

/// <param name="WithMessage">It came with an email, whose note is announced already.</param>
internal sealed record FileFacts(bool IsPublic, bool WithMessage);

internal sealed record AutomationNotice(IReadOnlyList<NotifyRecipient> Recipients, string Message, string RuleName);

internal sealed record PlannedNotification(Guid RecipientId, NotificationKind Kind);

/// <summary>The people to notify about one event, and whether the item's group should hear about it too.</summary>
internal sealed record NotificationPlan(IReadOnlyList<PlannedNotification> People, NotificationKind? GroupKind);

/// <summary>
/// Decides who hears about what. Pure, so the rules are easy to read and test:
/// <list type="bullet">
/// <item>Created: the requester gets <see cref="NotificationKind.Received"/>; an assignee, or else the group, hears it was routed to them.</item>
/// <item>Assignment changed: the new assignee, or (when unassigned) the new group.</item>
/// <item>Resolved: the requester.</item>
/// <item>A catalog request's fulfilment tasks: as above, but the requester hears about the request, not when each task opens or is done.</item>
/// <item>Note: a public note reaches the requester; any note reaches the assignee; a requester's note on an unassigned item reaches the group.</item>
/// <item>SLA warning or breach: the assignee, or (when unassigned) the group. Requesters aren't told.</item>
/// <item>Automation Notify: whichever of the requester, assignee and group members the rule chose.</item>
/// <item>Approval: a stage's approvers when it opens; whoever asked, and the assignee, when it's approved, rejected, superseded or expired.</item>
/// <item>Files: as for notes, except those that came with an email.</item>
/// <item>A live chat: once, when it ends. The requester, and the assignee or group, if they have messages they haven't seen.</item>
/// <item>Watchers: status changes, and notes and files they may see. Someone made a watcher by another person hears that too.</item>
/// </list>
/// Nobody is notified of their own action, and each person gets at most one notification per event.
/// </summary>
internal static class NotificationPlanner
{
    public static NotificationPlan Plan(EventFacts evt, ItemFacts item, IReadOnlyList<WatcherSnapshot>? watchers = null)
    {
        ArgumentNullException.ThrowIfNull(evt);
        ArgumentNullException.ThrowIfNull(item);

        var people = new List<PlannedNotification>();
        NotificationKind? groupKind = null;
        void Add(Guid? recipient, NotificationKind kind)
        {
            if (recipient is { } id && id != evt.ActorId && people.TrueForAll(p => p.RecipientId != id))
            {
                people.Add(new PlannedNotification(id, kind));
            }
        }

        switch (evt.Type)
        {
            case WorkItemEvents.Created:
                // An acknowledgement, so it goes to requesters who raised the item themselves too.
                if (!item.IsFulfilmentTask)
                {
                    people.Add(new PlannedNotification(item.RequesterId, NotificationKind.Received));
                }

                RoutedTo(NotificationKind.AssignedToYou);
                break;

            case WorkItemEvents.Updated when evt.ChangedFields.Contains("assigneeId") || evt.ChangedFields.Contains("assignmentGroupId"):
                RoutedTo(NotificationKind.AssignedToYou);
                break;

            case WorkItemEvents.StateChanged when evt.StateCategory == "Resolved" && !item.IsFulfilmentTask:
                Add(item.RequesterId, NotificationKind.Resolved);
                break;

            case WorkItemEvents.NoteAdded when evt.Note is { InChat: false } note:
                if (note.IsPublic)
                {
                    Add(item.RequesterId, NotificationKind.Replied);
                }

                Add(item.AssigneeId, NotificationKind.NoteAdded);
                if (item.AssigneeId is null && item.GroupId is not null && note.AuthorId == item.RequesterId)
                {
                    groupKind = NotificationKind.NoteAdded;
                }

                break;

            case WorkItemEvents.ChatEnded when evt.Chat is { } chat:
                if (chat.UnseenByRequester)
                {
                    Add(item.RequesterId, NotificationKind.Replied);
                }

                if (chat.UnseenByTeam)
                {
                    Escalate(NotificationKind.NoteAdded);
                }

                break;

            case WorkItemEvents.AttachmentAdded when evt.File is { WithMessage: false } file:
                if (file.IsPublic)
                {
                    Add(item.RequesterId, NotificationKind.FileAdded);
                }

                Add(item.AssigneeId, NotificationKind.FileAdded);
                if (item.AssigneeId is null && item.GroupId is not null && evt.ActorId == item.RequesterId)
                {
                    groupKind = NotificationKind.FileAdded;
                }

                break;

            case SlaEvents.Warning:
                Escalate(NotificationKind.SlaWarning);
                break;

            case SlaEvents.Breached:
                Escalate(NotificationKind.SlaBreached);
                break;

            case WorkItemEvents.ApprovalRequested or WorkItemEvents.ApprovalDecided when evt.Approval is { Status: "Pending" } opened:
                foreach (var approver in opened.ApproverIds)
                {
                    Add(approver, NotificationKind.ApprovalRequested);
                }

                break;

            case WorkItemEvents.ApprovalReminder when evt.Approval is { Status: "Pending" } waiting:
                foreach (var approver in waiting.ApproverIds)
                {
                    Add(approver, NotificationKind.ApprovalReminder);
                }

                break;

            case WorkItemEvents.ApprovalCompleted when evt.Approval is { Status: "Approved" or "Rejected" or "Superseded" or "Expired" } done:
                Add(done.RequestedById, NotificationKind.ApprovalCompleted);
                Add(item.AssigneeId, NotificationKind.ApprovalCompleted);
                break;

            case AutomationEvents.Notify when evt.Automation is { } notice:
                if (notice.Recipients.Contains(NotifyRecipient.Requester))
                {
                    Add(item.RequesterId, NotificationKind.Automation);
                }

                if (notice.Recipients.Contains(NotifyRecipient.Assignee))
                {
                    Add(item.AssigneeId, NotificationKind.Automation);
                }

                if (notice.Recipients.Contains(NotifyRecipient.AssignmentGroup) && item.GroupId is not null)
                {
                    groupKind = NotificationKind.Automation;
                }

                break;
        }

        // Last, so someone who hears about it for another reason is told that one.
        foreach (var watcher in (watchers ?? []).Where(IsForWatcher))
        {
            Add(watcher.PersonId, NotificationKind.Watching);
        }

        return new NotificationPlan(people, groupKind);

        bool IsForWatcher(WatcherSnapshot watcher) => evt.Type switch
        {
            WorkItemEvents.StateChanged => true,
            WorkItemEvents.NoteAdded => evt.Note is { InChat: false } note && (note.IsPublic || watcher.ReadsInternal),
            WorkItemEvents.AttachmentAdded => evt.File is { WithMessage: false } file && (file.IsPublic || watcher.ReadsInternal),
            WorkItemEvents.ChatEnded => true,
            WorkItemEvents.WatcherAdded => watcher.PersonId == evt.NewWatcherId,
            _ => false,
        };

        void Escalate(NotificationKind kind)
        {
            if (item.AssigneeId is not null)
            {
                Add(item.AssigneeId, kind);
            }
            else if (item.GroupId is not null)
            {
                groupKind = kind;
            }
        }

        void RoutedTo(NotificationKind assigneeKind)
        {
            if (item.AssigneeId is not null)
            {
                Add(item.AssigneeId, assigneeKind);
            }
            else if (item.GroupId is not null && (evt.Type == WorkItemEvents.Created || evt.ChangedFields.Contains("assignmentGroupId")))
            {
                groupKind = NotificationKind.AssignedToGroup;
            }
        }
    }
}
