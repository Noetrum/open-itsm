namespace Noetrum.Modules.Notifications.Domain;

/// <summary>Why someone was notified.</summary>
/// <remarks>A code vocabulary: new kinds will be added (approvals and more), so clients should show unknown kinds by their summary.</remarks>
public enum NotificationKind
{
    /// <summary>To the requester: their item was raised.</summary>
    Received = 0,

    /// <summary>To the new assignee.</summary>
    AssignedToYou = 1,

    /// <summary>To the members of a group an unassigned item was routed to.</summary>
    AssignedToGroup = 2,

    /// <summary>To the requester: someone else added a public note.</summary>
    Replied = 3,

    /// <summary>To the assignee (or, for a requester's note on an unassigned item, the group): someone else added a note.</summary>
    NoteAdded = 4,

    /// <summary>To the requester: their item was resolved.</summary>
    Resolved = 5,

    /// <summary>To the assignee (or, when unassigned, the group): an SLA target is close.</summary>
    SlaWarning = 6,

    /// <summary>To the assignee (or, when unassigned, the group): an SLA target was missed.</summary>
    SlaBreached = 7,

    /// <summary>An automation rule's Notify action.</summary>
    Automation = 8,

    /// <summary>To the approvers of a stage of a change's approval: their decision is needed.</summary>
    ApprovalRequested = 9,

    /// <summary>To whoever asked for approval, and the assignee: the approval was approved, rejected, superseded or expired.</summary>
    ApprovalCompleted = 10,

    /// <summary>To the approvers of a stage that has waited long: their decision is still needed.</summary>
    ApprovalReminder = 11,

    /// <summary>To an item's technical owner, or else its support group: certificates, warranties or support end soon, or just did.</summary>
    ItemsExpiring = 12,

    /// <summary>To the requester (public files), the assignee or, for a requester's file on an unassigned item, the group: someone else added files.</summary>
    FileAdded = 13,

    /// <summary>To the item's watchers: its status changed, or a note or file they may see was added. Also to someone made a watcher by another person.</summary>
    Watching = 14,
}

/// <summary>
/// One in-app notification for one person, from one event. (<see cref="SourceEventId"/>, <see cref="RecipientId"/>,
/// <see cref="Kind"/>) is unique, so handling the same event twice notifies nobody twice.
/// </summary>
public sealed class Notification
{
    public const int SummaryMaxLength = 300;
    public const int ItemTitleMaxLength = 200;
    public const int ExcerptMaxLength = 500;
    public const int NumberMaxLength = 32;

    public Notification(Guid id, Guid recipientId, NotificationKind kind, Guid workItemId, string workItemNumber, string summary,
        string itemTitle, string? excerpt, Guid sourceEventId, DateTimeOffset createdAt)
    {
        Id = id;
        RecipientId = recipientId;
        Kind = kind;
        WorkItemId = workItemId;
        WorkItemNumber = workItemNumber;
        Summary = summary;
        ItemTitle = itemTitle;
        Excerpt = excerpt;
        SourceEventId = sourceEventId;
        CreatedAt = createdAt;
    }

    /// <summary>A notification about configuration items rather than a work item.</summary>
    /// <param name="configurationItemId">The item, when it's about one.</param>
    public static Notification AboutConfigurationItems(Guid id, Guid recipientId, NotificationKind kind, Guid? configurationItemId, string summary,
        string itemTitle, string? excerpt, Guid sourceEventId, DateTimeOffset createdAt) =>
        new(id, recipientId, kind, Guid.Empty, string.Empty, summary, itemTitle, excerpt, sourceEventId, createdAt) { ConfigurationItemId = configurationItemId };

    public Guid Id { get; private init; }

    public Guid RecipientId { get; private init; }

    public NotificationKind Kind { get; private init; }

    /// <summary>All zeros when it isn't about a work item; <see cref="WorkItemNumber"/> is then empty.</summary>
    public Guid WorkItemId { get; private init; }

    public string WorkItemNumber { get; private init; }

    /// <summary>The configuration item it's about; null for work items, and when it's about several.</summary>
    public Guid? ConfigurationItemId { get; private init; }

    /// <summary>One line, such as "Nina replied on INC000042".</summary>
    public string Summary { get; private init; }

    public string ItemTitle { get; private init; }

    /// <summary>The start of a public note, or a question to the recipient; never set for internal notes.</summary>
    public string? Excerpt { get; private init; }

    public Guid SourceEventId { get; private init; }

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset? ReadAt { get; private set; }

    public void MarkRead(DateTimeOffset now) => ReadAt ??= now;
}
