namespace Noetrum.Modules.Automation.Domain;

/// <summary>
/// What an automation action does. Clients must accept values added in later versions (the API treats
/// response enums as extensible).
/// </summary>
public enum ActionKind
{
    /// <summary>Sets fields from JSON Logic expressions: <c>title</c>, <c>description</c>, <c>priority</c> or <c>ext.&lt;field&gt;</c>.</summary>
    SetFields = 0,

    /// <summary>Sets the assignment group and assignee (the assignee must be a member of the group).</summary>
    Assign = 1,

    /// <summary>Moves the item to a status, following its lifecycle's transitions.</summary>
    SetStatus = 2,

    /// <summary>Creates another work item (e.g. a follow-up task) for the same requester.</summary>
    CreateWorkItem = 3,

    /// <summary>Adds a public or internal note written by the rule.</summary>
    AddNote = 4,

    /// <summary>Notifies the requester, assignee and/or assignment group in the app and by email.</summary>
    Notify = 5,

    /// <summary>Sends a signed event about the item to one webhook whose owner subscribed it to <c>automation.webhook</c>.</summary>
    CallWebhook = 6,
}
