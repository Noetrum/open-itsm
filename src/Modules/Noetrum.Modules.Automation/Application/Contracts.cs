using System.Text.Json.Nodes;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Automation.Domain;

namespace Noetrum.Modules.Automation.Application;

/// <summary>One step of a rule. Which properties apply depends on <paramref name="Kind"/>.</summary>
/// <param name="Assignments">SetFields: path (<c>title</c>, <c>description</c>, <c>priority</c>, <c>ext.&lt;field&gt;</c>) to a JSON Logic expression or literal.</param>
/// <param name="AssignmentGroupId">Assign and CreateWorkItem: the group.</param>
/// <param name="AssigneeId">Assign and CreateWorkItem: a member of the group, or <c>null</c> for nobody.</param>
/// <param name="Status">SetStatus: the status key to move to.</param>
/// <param name="TypeKey">CreateWorkItem: the type of the new item.</param>
/// <param name="Title">CreateWorkItem: JSON Logic expression or literal for the title.</param>
/// <param name="Description">CreateWorkItem: JSON Logic expression or literal for the description.</param>
/// <param name="Priority">CreateWorkItem: the new item's priority (default 3).</param>
/// <param name="Ext">CreateWorkItem: extension field to JSON Logic expression or literal.</param>
/// <param name="Body">AddNote: JSON Logic expression or literal for the note's text.</param>
/// <param name="Visibility">AddNote: <c>Public</c> (the requester sees it) or <c>Internal</c>.</param>
/// <param name="Recipients">Notify: who to tell.</param>
/// <param name="Message">Notify: JSON Logic expression or literal for the message: plain text, shown up to 500 characters in the app and in full by email.</param>
/// <param name="WebhookId">CallWebhook: a webhook from <c>GET /api/v1/automation/webhook-targets</c>.</param>
public sealed record AutomationActionDto(
    ActionKind Kind,
    JsonObject? Assignments = null,
    Guid? AssignmentGroupId = null,
    Guid? AssigneeId = null,
    string? Status = null,
    string? TypeKey = null,
    JsonNode? Title = null,
    JsonNode? Description = null,
    int? Priority = null,
    JsonObject? Ext = null,
    JsonNode? Body = null,
    string? Visibility = null,
    IReadOnlyList<NotifyRecipient>? Recipients = null,
    JsonNode? Message = null,
    Guid? WebhookId = null);

/// <summary>When a scheduled rule runs and which work items it acts on.</summary>
/// <param name="EveryMinutes">Minutes between runs: 15 to 10080 (a week).</param>
/// <param name="Filter">
/// The work item list's JSON Logic filter, run in the database. Dates can be relative:
/// <c>{"&lt;": [{"var": "updatedAt"}, {"ago": [3, "days"]}]}</c>.
/// </param>
/// <param name="RepeatEveryMinutes">
/// Unset, the rule acts on an item once, and again only after the item changes. Set, it also acts again once this
/// long has passed since it last did (at least <paramref name="EveryMinutes"/>, at most 30 days), such as a daily
/// reminder on items still waiting.
/// </param>
public sealed record AutomationScheduleDto(int EveryMinutes, JsonObject Filter, int? RepeatEveryMinutes = null);

/// <param name="TypeKey">The rule applies to this work item type and every type derived from it.</param>
/// <param name="Triggers">Event types: <c>workitem.created</c>, <c>workitem.updated</c>, <c>workitem.state_changed</c>;
/// or <c>schedule</c> alone, with <paramref name="Schedule"/>, to run on a schedule.</param>
/// <param name="Condition">JSON Logic over the record (core fields at the root, extension fields under <c>ext</c>) and
/// the event under <c>event</c> (<c>type</c>, <c>changedFields</c>, <c>fromStatus</c>, <c>toStatus</c>). Omit for always.
/// Scheduled rules choose items with their schedule's filter instead.</param>
/// <param name="Schedule">Required for, and only for, scheduled rules.</param>
public sealed record CreateAutomationRuleRequest(
    string Key,
    string Name,
    string TypeKey,
    IReadOnlyList<string> Triggers,
    IReadOnlyList<AutomationActionDto> Actions,
    JsonObject? Condition = null,
    string? Description = null,
    bool IsEnabled = true,
    int Order = 0,
    AutomationScheduleDto? Schedule = null);

/// <summary>Replaces a rule's definition; its key can't change.</summary>
public sealed record UpdateAutomationRuleRequest(
    string Name,
    string TypeKey,
    IReadOnlyList<string> Triggers,
    IReadOnlyList<AutomationActionDto> Actions,
    JsonObject? Condition = null,
    string? Description = null,
    bool IsEnabled = true,
    int Order = 0,
    AutomationScheduleDto? Schedule = null);

public sealed record AutomationRuleDto(
    string Key,
    string Name,
    string? Description,
    bool IsEnabled,
    string TypeKey,
    IReadOnlyList<string> Triggers,
    JsonObject? Condition,
    IReadOnlyList<AutomationActionDto> Actions,
    int Order,
    AutomationScheduleDto? Schedule = null);

public sealed record VersionedAutomationRule(AutomationRuleDto Rule, ulong Version);

public sealed record AutomationRunDto(
    Guid Id,
    string RuleKey,
    Guid MessageId,
    string EventType,
    Guid WorkItemId,
    int Depth,
    RunStatus Status,
    int CompletedActions,
    string? Detail,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt);

/// <param name="NextBefore">Pass as <c>before</c> to fetch the next (older) page; <c>null</c> on the last page.</param>
public sealed record AutomationRunPage(IReadOnlyList<AutomationRunDto> Items, Guid? NextBefore);

/// <summary>Tries a rule on a sample record without changing anything.</summary>
/// <param name="Record">A record shaped like the ones conditions see (core fields at the root, <c>ext</c> for extension fields).</param>
/// <param name="RuleKey">A saved rule to test; or send <paramref name="Draft"/>.</param>
/// <param name="Draft">An unsaved rule to test.</param>
public sealed record AutomationTestRequest(
    JsonObject Record,
    string EventType = "workitem.updated",
    IReadOnlyList<string>? ChangedFields = null,
    string? FromStatus = null,
    string? ToStatus = null,
    string? RuleKey = null,
    CreateAutomationRuleRequest? Draft = null);

/// <param name="Effect">The merge patch an update action would apply, or the work item a create action would make.</param>
public sealed record PlannedActionDto(ActionKind Kind, JsonObject Effect);

/// <param name="Matched">Whether the condition holds for the sample.</param>
/// <param name="Actions">What the actions would do, when matched.</param>
/// <param name="Errors">Problems evaluating the condition or actions; a real run would fail with these.</param>
public sealed record AutomationTestResponse(bool Matched, IReadOnlyList<PlannedActionDto> Actions, IReadOnlyList<string> Errors);

public enum AutomationErrorKind
{
    Validation,
    NotFound,
    Conflict,
    PreconditionRequired,
    PreconditionFailed,
}

public sealed record AutomationError(AutomationErrorKind Kind, IReadOnlyDictionary<string, string[]> Errors)
{
    public static AutomationError Invalid(string field, string message) => new(AutomationErrorKind.Validation, new Dictionary<string, string[]> { [field] = [message] });

    public static AutomationError NotFound(string what) => new(AutomationErrorKind.NotFound, new Dictionary<string, string[]> { [string.Empty] = [what] });

    public static AutomationError Conflict(string field, string message) => new(AutomationErrorKind.Conflict, new Dictionary<string, string[]> { [field] = [message] });

    public static AutomationError PreconditionRequired { get; } = new(AutomationErrorKind.PreconditionRequired, new Dictionary<string, string[]> { [string.Empty] = ["Send the current ETag in If-Match."] });

    public static AutomationError PreconditionFailed { get; } = new(AutomationErrorKind.PreconditionFailed, new Dictionary<string, string[]> { [string.Empty] = ["The rule changed since you read it. Reload it and try again."] });
}

public sealed record AutomationResult<T>(T? Value, AutomationError? Error)
{
    public bool IsSuccess => Error is null;

    public static implicit operator AutomationResult<T>(AutomationError error) => new(default, error);

    public static implicit operator AutomationResult<T>(T value) => new(value, null);
}
