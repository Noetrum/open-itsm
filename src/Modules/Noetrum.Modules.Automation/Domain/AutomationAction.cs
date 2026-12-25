namespace Noetrum.Modules.Automation.Domain;

/// <summary>
/// What an automation action does. Clients must accept values added in later versions (the API treats
/// response enums as extensible); notes, notifications and webhooks arrive with their modules.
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
}
