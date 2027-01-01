using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="RequesterId">Person id of the requester; defaults to the caller. Anyone else needs <c>workitems.create_on_behalf</c>.</param>
/// <param name="AssigneeId">Requires <paramref name="AssignmentGroupId"/>, and the assignee must be a member of that group.</param>
/// <param name="Ext">Values for admin-defined fields of the type and its ancestors.</param>
/// <remarks>
/// The built-in ITIL fields (category onwards) depend on the core type: see <c>coreFields</c> on
/// <c>GET /types/{key}</c>. Incidents have severity, impact, urgency and majorIncident; service requests have
/// requestedForId and dueAt; problems have impact, urgency, rootCause, workaround and knownError; changes have
/// changeType, risk, impact, the planned window and the plans. All have category and the resolution fields. Values for
/// fields the type doesn't have are refused.
/// </remarks>
public sealed record CreateWorkItemRequest(
    string? TypeKey,
    string? Title,
    string? Description,
    int? Priority,
    Guid? RequesterId,
    Guid? AssignmentGroupId,
    Guid? AssigneeId,
    JsonObject? Ext,
    string? Category = null,
    string? Subcategory = null,
    string? Channel = null,
    int? Severity = null,
    int? Impact = null,
    int? Urgency = null,
    bool? MajorIncident = null,
    string? ResolutionCode = null,
    string? ResolutionNotes = null,
    Guid? RequestedForId = null,
    DateTimeOffset? DueAt = null,
    string? RootCause = null,
    string? Workaround = null,
    bool? KnownError = null,
    string? ChangeType = null,
    int? Risk = null,
    DateTimeOffset? PlannedStartAt = null,
    DateTimeOffset? PlannedEndAt = null,
    string? ImplementationPlan = null,
    string? BackoutPlan = null,
    string? TestPlan = null,
    string? BusinessJustification = null)
{
    /// <summary>The ITIL values that were sent, by record path.</summary>
    internal JsonObject ItilValues()
    {
        var values = new JsonObject
        {
            ["category"] = Category,
            ["subcategory"] = Subcategory,
            ["channel"] = Channel,
            ["severity"] = Severity,
            ["impact"] = Impact,
            ["urgency"] = Urgency,
            ["majorIncident"] = MajorIncident,
            ["resolutionCode"] = ResolutionCode,
            ["resolutionNotes"] = ResolutionNotes,
            ["requestedForId"] = RequestedForId?.ToString(),
            ["dueAt"] = Iso(DueAt),
            ["rootCause"] = RootCause,
            ["workaround"] = Workaround,
            ["knownError"] = KnownError,
            ["changeType"] = ChangeType,
            ["risk"] = Risk,
            ["plannedStartAt"] = Iso(PlannedStartAt),
            ["plannedEndAt"] = Iso(PlannedEndAt),
            ["implementationPlan"] = ImplementationPlan,
            ["backoutPlan"] = BackoutPlan,
            ["testPlan"] = TestPlan,
            ["businessJustification"] = BusinessJustification,
        };
        foreach (var key in values.Where(v => v.Value is null).Select(v => v.Key).ToList())
        {
            values.Remove(key);
        }

        return values;
    }

    private static string? Iso(DateTimeOffset? at) => at?.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed record PersonRefDto(Guid Id, string DisplayName);

public sealed record GroupRefDto(Guid Id, string Key, string Name);

public sealed record WorkItemDto(
    Guid Id,
    string Number,
    string TypeKey,
    string CoreTypeKey,
    string Title,
    string? Description,
    string Status,
    string StatusLabel,
    StateCategory StateCategory,
    int Priority,
    PersonRefDto Requester,
    PersonRefDto CreatedBy,
    GroupRefDto? AssignmentGroup,
    PersonRefDto? Assignee,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ResolvedAt,
    DateTimeOffset? ClosedAt,
    JsonObject Ext,
    WorkItemItilDto Itil)
{
    /// <summary>What was requested from the service catalog. Only given when reading a single item, not in lists.</summary>
    public CatalogRequestDto? CatalogRequest { get; init; }
}

/// <summary>
/// The built-in ITIL fields. Which ones a type has depends on its core type (see <c>coreFields</c> on
/// <c>GET /types/{key}</c>); the others are always null. Choice values are list keys.
/// </summary>
/// <param name="Severity">Incidents: 1 (Critical) to 4 (Low).</param>
/// <param name="Impact">Incidents, service requests, problems and changes: 1 (High) to 3 (Low).</param>
/// <param name="Urgency">Incidents, service requests and problems: 1 (High) to 3 (Low).</param>
/// <param name="RequestedFor">Service requests: who the request is for; they can see it like the requester.</param>
/// <param name="KnownError">Problems: the root cause or a workaround is documented.</param>
/// <param name="ChangeType">Changes: a key from the change_type list (standard, normal, emergency by default).</param>
/// <param name="Risk">Changes: 1 (High) to 3 (Low).</param>
/// <param name="PlannedEndAt">Changes: never before <paramref name="PlannedStartAt"/>.</param>
/// <param name="BusinessJustification">Service requests: why it's needed.</param>
public sealed record WorkItemItilDto(
    string? Category,
    string? Subcategory,
    string? Channel,
    int? Severity,
    int? Impact,
    int? Urgency,
    bool? MajorIncident,
    string? ResolutionCode,
    string? ResolutionNotes,
    PersonRefDto? RequestedFor,
    DateTimeOffset? DueAt,
    string? RootCause,
    string? Workaround,
    bool? KnownError,
    string? ChangeType,
    int? Risk,
    DateTimeOffset? PlannedStartAt,
    DateTimeOffset? PlannedEndAt,
    string? ImplementationPlan,
    string? BackoutPlan,
    string? TestPlan,
    string? BusinessJustification);

/// <param name="NextBefore">Pass as <c>before</c> to fetch the next (older) page; <c>null</c> on the last page and when the list is sorted.</param>
/// <param name="NextCursor">Pass as <c>cursor</c>, with the same <c>sort</c>, to fetch the next page in any order; <c>null</c> on the last page.</param>
public sealed record WorkItemPage(IReadOnlyList<WorkItemDto> Items, Guid? NextBefore, string? NextCursor = null);

/// <param name="Filter">Optional JSON Logic expression over the fields in <see cref="WorkItemFilter.Fields"/>.</param>
/// <param name="Sort">A field in <see cref="WorkItemSort.Fields"/>, with <c>-</c> in front for descending; newest first by default.</param>
/// <param name="Cursor">The previous page's <see cref="WorkItemPage.NextCursor"/>.</param>
public sealed record WorkItemQuery(
    string? TypeKey, string? CoreType, string? Status, Guid? Before, int? Limit, string? Filter = null, string? Search = null, string? Sort = null, string? Cursor = null);

/// <param name="Watching">Whether the caller follows the item.</param>
/// <param name="People">Everyone who follows it; null without <c>workitems.read_internal</c> on the item.</param>
/// <param name="CanManage">May add and remove others.</param>
/// <param name="CanAddWithoutAccess">Those others may be people who can't open the item.</param>
public sealed record WatchersDto(bool Watching, IReadOnlyList<PersonRefDto>? People, bool CanManage, bool CanAddWithoutAccess);

/// <param name="Score">1 (very dissatisfied) to 5 (very satisfied).</param>
public sealed record SurveyAnswerDto(int Score, string? Comment, DateTimeOffset AnsweredAt);

/// <param name="CanAnswer">The caller is the requester and can rate the item now, or change their rating.</param>
/// <param name="AnswerUntil">Until when they can.</param>
/// <param name="Answer">For the requester and those with <c>workitems.read_internal</c> on the item; null when there is none or it isn't shown.</param>
public sealed record SurveyDto(bool CanAnswer, DateTimeOffset? AnswerUntil, SurveyAnswerDto? Answer);

/// <param name="Score">1 (very dissatisfied) to 5 (very satisfied).</param>
/// <param name="Comment">At most 2,000 characters.</param>
public sealed record AnswerSurveyRequest(int Score, string? Comment = null);

public sealed record SurveyResultDto(Guid WorkItemId, string Number, string Title, int Score, string? Comment, DateTimeOffset AnsweredAt);

/// <param name="By">The field the items are grouped by.</param>
/// <param name="Total">Every matching item, including those in groups left out.</param>
/// <param name="GroupCount">How many groups there are. Only the 100 largest are returned.</param>
public sealed record WorkItemGroups(string By, int Total, int GroupCount, IReadOnlyList<WorkItemGroupDto> Groups);

/// <param name="Value">The field's value, or <c>null</c> for items without one.</param>
/// <param name="StateCategory">Set when grouping by status or state.</param>
/// <param name="Filter">JSON Logic that matches this group. Combine it with the list's own filter using <c>and</c> to list the items.</param>
public sealed record WorkItemGroupDto(string? Value, string Label, int Count, StateCategory? StateCategory, string Filter);

/// <param name="Source">The integration client that linked the id; each integration has its own namespace.</param>
public sealed record ExternalRefDto(string Source, string ExternalId, DateTimeOffset CreatedAt);

/// <summary>The outcome of an upsert by external id.</summary>
public sealed record UpsertedWorkItem(VersionedWorkItem Item, bool Created);

/// <param name="Body">Plain text, at most 32,000 characters.</param>
/// <param name="Visibility">Required. <c>Public</c> notes are shown to the requester; <c>Internal</c> ones need <c>workitems.read_internal</c>.</param>
public sealed record AddNoteRequest(string? Body, NoteVisibility? Visibility);

/// <summary>Who did something on the timeline.</summary>
/// <remarks>A code vocabulary that may gain values; show unknown kinds by their display name.</remarks>
public enum TimelineActorKind
{
    Person,
    Integration,
    Automation,
    System,
}

/// <param name="PersonId">Set for people and integrations.</param>
/// <param name="AutomationRule">Set when an automation rule acted.</param>
public sealed record TimelineActorDto(TimelineActorKind Kind, Guid? PersonId, string DisplayName, string? AutomationRule);

/// <param name="ChatId">The chat it was a message in; null for ordinary notes.</param>
public sealed record NoteDto(Guid Id, Guid WorkItemId, string Body, NoteVisibility Visibility, TimelineActorDto Author, DateTimeOffset CreatedAt, Guid? ChatId = null);

/// <summary>A file on a work item. Download it from <c>/work-items/{id}/attachments/{attachmentId}</c>.</summary>
/// <param name="Size">In bytes.</param>
/// <param name="Sha256">Of the contents, in lowercase hex.</param>
/// <param name="CanRemove">Whether the caller may remove it. A hint for showing controls; checked again when made.</param>
public sealed record AttachmentDto(
    Guid Id, Guid WorkItemId, string FileName, long Size, string Sha256, NoteVisibility Visibility, TimelineActorDto UploadedBy, DateTimeOffset CreatedAt, bool CanRemove);

/// <summary>A file to download.</summary>
public sealed record AttachmentFile(string FileName, byte[] Content);

/// <param name="NextBefore">Pass as <c>before</c> to fetch older notes; <c>null</c> on the last page.</param>
public sealed record NotePage(IReadOnlyList<NoteDto> Items, Guid? NextBefore);

/// <remarks>A code vocabulary that may gain values; skip kinds you don't know.</remarks>
public enum TimelineEntryKind
{
    Created,
    Changed,
    Note,
}

/// <summary>Which part of a timeline to read.</summary>
public enum TimelineFilter
{
    All,

    /// <summary>What people wrote.</summary>
    Notes,

    /// <summary>The audit history: creation and field changes.</summary>
    Changes,
}

/// <param name="Field">The field's path, such as <c>status</c>, <c>assigneeId</c> or <c>ext.severity</c>.</param>
/// <param name="OldDisplay">Display text for people, groups and statuses; null for other fields.</param>
/// <param name="RuleKey">Set when a business rule, rather than the actor, produced the new value.</param>
public sealed record TimelineChangeDto(string Field, JsonNode? Old, JsonNode? New, string? OldDisplay, string? NewDisplay, string? RuleKey);

/// <param name="Changes">Field changes for <c>created</c> and <c>changed</c> entries; empty for notes.</param>
/// <param name="Note">Set for <c>note</c> entries.</param>
public sealed record TimelineEntryDto(Guid Id, TimelineEntryKind Kind, DateTimeOffset OccurredAt, TimelineActorDto Actor, IReadOnlyList<TimelineChangeDto> Changes, NoteDto? Note);

/// <param name="NextBefore">Pass as <c>before</c> to fetch older entries; <c>null</c> on the last page.</param>
public sealed record TimelinePage(IReadOnlyList<TimelineEntryDto> Items, Guid? NextBefore);

/// <summary>A work item together with its concurrency token (served as the ETag).</summary>
public sealed record VersionedWorkItem(WorkItemDto Item, ulong Version);

public enum WorkItemErrorKind
{
    Validation,
    NotFound,
    Forbidden,
    PreconditionRequired,
    PreconditionFailed,
    Conflict,
}

public sealed record WorkItemError(WorkItemErrorKind Kind, IReadOnlyDictionary<string, string[]> Errors)
{
    public string Detail => Errors.Values.SelectMany(v => v).FirstOrDefault() ?? Kind.ToString();

    public static WorkItemError Invalid(IReadOnlyDictionary<string, string[]> errors) => new(WorkItemErrorKind.Validation, errors);

    public static WorkItemError Invalid(string field, string message) => Invalid(new Dictionary<string, string[]> { [field] = [message] });

    public static WorkItemError NotFound { get; } = Single(WorkItemErrorKind.NotFound, "Work item not found.");

    public static WorkItemError Forbidden(string message) => Single(WorkItemErrorKind.Forbidden, message);

    public static WorkItemError PreconditionRequired { get; } =
        Single(WorkItemErrorKind.PreconditionRequired, "Send If-Match with the ETag from your last read of this work item.");

    public static WorkItemError PreconditionFailed { get; } =
        Single(WorkItemErrorKind.PreconditionFailed, "The work item changed since you read it. Re-read it and try again.");

    public static WorkItemError Conflict(string message) => Single(WorkItemErrorKind.Conflict, message);

    public static WorkItemError Missing(string message) => Single(WorkItemErrorKind.NotFound, message);

    public static WorkItemError PreconditionFailedBecause(string message) => Single(WorkItemErrorKind.PreconditionFailed, message);

    private static WorkItemError Single(WorkItemErrorKind kind, string message) =>
        new(kind, new Dictionary<string, string[]> { [string.Empty] = [message] });
}

public sealed record WorkItemResult<T>(T? Value, WorkItemError? Error)
{
    public static implicit operator WorkItemResult<T>(WorkItemError error) => new(default, error);

    public static implicit operator WorkItemResult<T>(T value) => new(value, null);
}

/// <param name="Kind"><c>CausedBy</c> (incident → problem), <c>FixedBy</c> (incident or problem → change), <c>DuplicateOf</c> or <c>RelatedTo</c>.</param>
/// <param name="TargetId">The other work item; the caller must be able to read it.</param>
public sealed record AddRelationRequest(WorkItemRelationKind? Kind, Guid? TargetId);

/// <summary>Which end of the relation the item you asked about is.</summary>
/// <remarks>A code vocabulary that may gain values.</remarks>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<RelationDirection>))]
public enum RelationDirection
{
    /// <summary>This item is the source: "this item {kind} the other".</summary>
    Outgoing,

    /// <summary>This item is the target: "the other item {kind} this one".</summary>
    Incoming,
}

/// <param name="Kind">May gain values; show unknown kinds by name.</param>
public sealed record WorkItemRelationDto(Guid Id, WorkItemRelationKind Kind, RelationDirection Direction, RelatedWorkItemDto Other, DateTimeOffset CreatedAt);

/// <param name="Workaround">A problem's workaround, so people working a related incident can apply it.</param>
/// <param name="KnownError">Whether the problem is a known error.</param>
public sealed record RelatedWorkItemDto(
    Guid Id, string Number, string TypeKey, string CoreTypeKey, string Title, string Status, string StatusLabel, StateCategory StateCategory, int Priority,
    string? Workaround = null, bool? KnownError = null);

/// <summary>What the caller may do with a work item, within their permissions' scopes. A hint for showing controls; actions are checked when made.</summary>
/// <param name="CanWriteInternal">May add internal notes (comment and read internal notes on this item).</param>
/// <param name="CanEscalate">May send this item to another team's tracker.</param>
/// <param name="CanAttach">May add files; internal ones also need <c>workitems.read_internal</c>.</param>
public sealed record WorkItemCapabilities(bool CanUpdate, bool CanAssign, bool CanComment, bool CanWriteInternal, bool CanEscalate, bool CanAttach);
