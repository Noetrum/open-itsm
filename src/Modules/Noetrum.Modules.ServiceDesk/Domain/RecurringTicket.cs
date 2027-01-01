using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>A ticket the service desk needs again and again, such as a monthly check, and when to create it.</summary>
[Audited("servicedesk.recurring_ticket")]
public sealed class RecurringTicket(Guid id, DateTimeOffset createdAt)
{
    public const int NameMaxLength = 100;
    public const int MaxCount = 200;
    public const int MaxDueAfterDays = 365;

    public Guid Id { get; private init; } = id;

    public string Name { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;

    /// <summary>The request the ticket is created from, as the API takes it, always with its requester.</summary>
    public JsonObject Ticket { get; set; } = [];

    public Recurrence Recurrence { get; set; } = new();

    /// <summary>When set, the ticket is due this many days after it's created.</summary>
    public int? DueAfterDays { get; set; }

    /// <summary>Leaves a turn out while the ticket from an earlier one is still open.</summary>
    public bool SkipWhileOpen { get; set; }

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    [AuditIgnore]
    public ulong Version { get; private set; }
}

/// <summary>
/// Where a recurring ticket is in its schedule. Kept apart from it, so that the scheduler's bookkeeping doesn't change the
/// ETag under someone who is editing it, and its audit history has only people's changes.
/// </summary>
public sealed class RecurringTicketState(Guid recurringTicketId)
{
    public const int ProblemMaxLength = 500;

    public Guid RecurringTicketId { get; private init; } = recurringTicketId;

    /// <summary>Null while it's off or over.</summary>
    public DateTimeOffset? NextRunAt { get; private set; }

    public DateTimeOffset? LastRunAt { get; private set; }

    public Guid? LastWorkItemId { get; private set; }

    /// <summary>Why the last turn created no ticket.</summary>
    public string? LastProblem { get; private set; }

    /// <summary>Two servers on the same turn: only one of them can save, and the ticket is in the same save.</summary>
    public ulong Version { get; private set; }

    public void Plan(DateTimeOffset? next) => NextRunAt = next;

    public void Created(Guid workItemId, DateTimeOffset now, DateTimeOffset? next) =>
        (LastWorkItemId, LastRunAt, LastProblem, NextRunAt) = (workItemId, now, null, next);

    public void NotCreated(string problem, DateTimeOffset now, DateTimeOffset? next) =>
        (LastProblem, LastRunAt, NextRunAt) = (problem.Length > ProblemMaxLength ? problem[..ProblemMaxLength] : problem, now, next);
}
