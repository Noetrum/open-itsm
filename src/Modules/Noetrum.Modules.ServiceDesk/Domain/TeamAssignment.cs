using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>How a team's new tickets find an assignee. May gain values.</summary>
public enum AssignmentMode
{
    /// <summary>They wait in the team's queue until someone takes them.</summary>
    Off = 0,

    /// <summary>To whoever was assigned one of the team's tickets longest ago.</summary>
    InTurn = 1,

    /// <summary>To whoever has the fewest open tickets, in any team.</summary>
    LeastOpen = 2,
}

/// <summary>A team whose tickets are assigned automatically. Teams without one leave them in their queue.</summary>
[Audited("servicedesk.team_assignment")]
public sealed class TeamAssignment(Guid groupId, AssignmentMode mode, DateTimeOffset updatedAt)
{
    public Guid GroupId { get; private init; } = groupId;

    public AssignmentMode Mode { get; private set; } = mode;

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; } = updatedAt;

    public void Use(AssignmentMode mode, DateTimeOffset now) => (Mode, UpdatedAt) = (mode, now);
}

/// <summary>Someone who isn't assigned tickets automatically for now, such as during leave. People can still assign them some.</summary>
[Audited("servicedesk.assignment_pause")]
public sealed class AssignmentPause(Guid personId, DateTimeOffset? until, DateTimeOffset createdAt)
{
    public Guid PersonId { get; private init; } = personId;

    /// <summary>Null until it's ended by hand.</summary>
    public DateTimeOffset? Until { get; private set; } = until;

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    public void ChangeEnd(DateTimeOffset? until) => Until = until;
}
