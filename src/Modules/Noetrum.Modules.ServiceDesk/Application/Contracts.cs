using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="Requester">OIDC subject of the requester; defaults to the caller. Anyone else needs <c>workitems.create_on_behalf</c>.</param>
/// <param name="Ext">Values for admin-defined fields of the type and its ancestors.</param>
public sealed record CreateWorkItemRequest(
    string? TypeKey,
    string? Title,
    string? Description,
    int? Priority,
    string? Requester,
    string? AssignmentGroup,
    string? Assignee,
    JsonObject? Ext);

public sealed record WorkItemDto(
    Guid Id,
    string Number,
    string TypeKey,
    string CoreTypeKey,
    string Title,
    string? Description,
    string Status,
    StateCategory StateCategory,
    int Priority,
    string Requester,
    string CreatedBy,
    string? AssignmentGroup,
    string? Assignee,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ResolvedAt,
    DateTimeOffset? ClosedAt,
    JsonObject Ext);

/// <param name="NextBefore">Pass as <c>before</c> to fetch the next (older) page; <c>null</c> on the last page.</param>
public sealed record WorkItemPage(IReadOnlyList<WorkItemDto> Items, Guid? NextBefore);

public sealed record WorkItemQuery(string? TypeKey, string? CoreType, string? Status, Guid? Before, int? Limit);

/// <summary>A work item together with its concurrency token (served as the ETag).</summary>
public sealed record VersionedWorkItem(WorkItemDto Item, uint Version);

public enum WorkItemErrorKind
{
    Validation,
    NotFound,
    Forbidden,
    PreconditionRequired,
    PreconditionFailed,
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

    private static WorkItemError Single(WorkItemErrorKind kind, string message) =>
        new(kind, new Dictionary<string, string[]> { [string.Empty] = [message] });
}

public sealed record WorkItemResult<T>(T? Value, WorkItemError? Error)
{
    public static implicit operator WorkItemResult<T>(WorkItemError error) => new(default, error);

    public static implicit operator WorkItemResult<T>(T value) => new(value, null);
}
