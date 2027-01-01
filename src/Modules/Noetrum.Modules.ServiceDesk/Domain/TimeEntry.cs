using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>Time someone spent on a work item. A mistake is removed and entered again.</summary>
/// <param name="assignmentGroupId">The item's team when it was entered, so that totals by team stay right when the item moves on.</param>
[Audited("servicedesk.time_entry")]
public sealed class TimeEntry(Guid id, Guid workItemId, Guid personId, Guid? assignmentGroupId, int minutes, DateOnly workedOn, string? comment, DateTimeOffset createdAt)
{
    public const int MaxMinutes = 24 * 60;
    public const int MaxDaysBack = 366;
    public const int MaxPerItem = 500;
    public const int CommentMaxLength = 500;

    public Guid Id { get; private init; } = id;

    public Guid WorkItemId { get; private init; } = workItemId;

    public Guid PersonId { get; private init; } = personId;

    public Guid? AssignmentGroupId { get; private init; } = assignmentGroupId;

    public int Minutes { get; private init; } = minutes;

    public DateOnly WorkedOn { get; private init; } = workedOn;

    public string? Comment { get; private init; } = comment;

    public DateTimeOffset CreatedAt { get; private init; } = createdAt;
}
