using System.Text.Json.Serialization;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <remarks>May gain values.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<ReleaseStatus>))]
public enum ReleaseStatus
{
    /// <summary>Deciding what goes in.</summary>
    Planning = 0,

    /// <summary>Settled, waiting for its window.</summary>
    Scheduled = 1,

    InProgress = 2,

    Completed = 3,

    Cancelled = 4,
}

/// <summary>Changes that go out together, with a plan and a window.</summary>
[Audited("servicedesk.release")]
public sealed class Release(Guid id, DateTimeOffset createdAt)
{
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 4000;
    public const int PlanMaxLength = 32_000;
    public const int MaxChanges = 200;

    public Guid Id { get; private init; } = id;

    public string Name { get; private set; } = string.Empty;

    public ReleaseStatus Status { get; private set; }

    public string? Description { get; private set; }

    /// <summary>Who does what in which order, how it's tested, and how to go back.</summary>
    public string? Plan { get; private set; }

    public DateTimeOffset? PlannedStartAt { get; private set; }

    public DateTimeOffset? PlannedEndAt { get; private set; }

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; } = createdAt;

    [AuditIgnore]
    public ulong Version { get; private set; }

    public void Replace(string name, ReleaseStatus status, string? description, string? plan, DateTimeOffset? plannedStartAt, DateTimeOffset? plannedEndAt, DateTimeOffset now) =>
        (Name, Status, Description, Plan, PlannedStartAt, PlannedEndAt, UpdatedAt) = (name, status, description, plan, plannedStartAt, plannedEndAt, now);
}

/// <summary>A change in a release. A change goes out once, so it's in one release at most.</summary>
[Audited("servicedesk.release_change")]
public sealed class ReleaseChange(Guid id, Guid releaseId, Guid workItemId)
{
    public Guid Id { get; private init; } = id;

    public Guid ReleaseId { get; private init; } = releaseId;

    public Guid WorkItemId { get; private init; } = workItemId;
}
