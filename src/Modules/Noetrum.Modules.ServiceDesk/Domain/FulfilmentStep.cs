namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>A task template on a catalog item: work to do for every request, in list order.</summary>
/// <param name="AssignmentGroupId">The team that does it; null for the team that handles the request.</param>
public sealed record CatalogTask(string Title, string? Description = null, Guid? AssignmentGroupId = null)
{
    /// <summary>Shorter than a work item's title, which also names the request.</summary>
    public const int TitleMaxLength = 150;
    public const int DescriptionMaxLength = 4000;
}

/// <remarks>Extensible: clients should tolerate values added later.</remarks>
public enum FulfilmentStepStatus
{
    /// <summary>Its task opens once the request is approved and the steps before it are done.</summary>
    Waiting = 0,

    /// <summary>Its task is open.</summary>
    Open = 1,
    Done = 2,

    /// <summary>The request was resolved or closed first.</summary>
    Cancelled = 3,
}

/// <summary>
/// One step of fulfilling a catalog request, copied from the item when it was submitted. Steps are done one at a time:
/// each becomes a task (<see cref="TaskId"/>) when the one before it is finished.
/// </summary>
public sealed class FulfilmentStep(Guid id, Guid workItemId, int position, string title, string? description, Guid? assignmentGroupId)
{
    public const int ProblemMaxLength = 1000;

    public Guid Id { get; private init; } = id;

    /// <summary>The request.</summary>
    public Guid WorkItemId { get; private init; } = workItemId;

    /// <summary>1 for the first step.</summary>
    public int Position { get; private init; } = position;

    public string Title { get; private init; } = title;

    public string? Description { get; private init; } = description;

    public Guid? AssignmentGroupId { get; private init; } = assignmentGroupId;

    public Guid? TaskId { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    /// <summary>Why its task couldn't be created, until it is.</summary>
    public string? Problem { get; private set; }

    /// <summary>Postgres <c>xmin</c>: two dispatchers can't both open the step's task.</summary>
    public ulong Version { get; private set; }

    public FulfilmentStepStatus Status =>
        CancelledAt is not null ? FulfilmentStepStatus.Cancelled
        : CompletedAt is not null ? FulfilmentStepStatus.Done
        : TaskId is not null ? FulfilmentStepStatus.Open
        : FulfilmentStepStatus.Waiting;

    public void Start(Guid taskId, DateTimeOffset now) => (TaskId, StartedAt, Problem) = (taskId, now, null);

    public void Complete(DateTimeOffset at) => CompletedAt = at;

    /// <summary>Its task was reopened.</summary>
    public void Reopen() => CompletedAt = null;

    public void Cancel(DateTimeOffset now) => (CancelledAt, Problem) = (now, null);

    /// <summary>The request was reopened: the step waits again, for a new task if its old one was closed with the request.</summary>
    public void Resume() => (TaskId, StartedAt, CancelledAt) = (null, null, null);

    public void Fail(string problem) => Problem = problem.Length > ProblemMaxLength ? problem[..ProblemMaxLength] : problem;
}
