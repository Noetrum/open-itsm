using System.Text.Json.Serialization;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>
/// Somewhere work can be escalated to, such as a Jira project. The integration that delivers there declares it, so
/// <see cref="ClientId"/> is the only one that sees what is sent to it.
/// </summary>
[Audited("servicedesk.escalation_destination")]
public sealed class EscalationDestination(Guid id, string clientId, string key, string name)
{
    public const int KeyMaxLength = 64;
    public const int NameMaxLength = 100;

    public Guid Id { get; private init; } = id;

    public string ClientId { get; private init; } = clientId;

    /// <summary>The integration's own name for it, unique among its destinations.</summary>
    public string Key { get; private init; } = key;

    public string Name { get; private set; } = name;

    /// <summary>False once its integration no longer offers it. Kept, because escalations refer to it.</summary>
    public bool IsActive { get; private set; } = true;

    public void Offer(string name) => (Name, IsActive) = (name, true);

    public void Withdraw() => IsActive = false;
}

/// <remarks>Extensible: clients should tolerate values added later.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<EscalationStatus>))]
public enum EscalationStatus
{
    /// <summary>Waiting for the integration to deliver it.</summary>
    Pending,

    /// <summary>An issue exists in the other system.</summary>
    Sent,

    /// <summary>The other system refused it; <see cref="Escalation.Problem"/> says why.</summary>
    Failed,

    /// <summary>Withdrawn before it was delivered.</summary>
    Cancelled,
}

/// <summary>What an issue's status means, whatever the other system calls it.</summary>
/// <remarks>Extensible: clients should tolerate values added later.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<EscalatedIssueState>))]
public enum EscalatedIssueState
{
    ToDo,
    InProgress,
    Done,

    /// <summary>Deleted, or moved out of the integration's sight.</summary>
    Missing,
}

/// <summary>An issue as its integration last reported it.</summary>
/// <param name="Id">The other system's lasting id; <paramref name="Key"/> can change when an issue moves.</param>
/// <param name="Url">Always https, because people click it.</param>
/// <param name="Status">In the other system's words.</param>
public sealed record EscalatedIssue(string Id, string Key, string Url, string Status, EscalatedIssueState State)
{
    public const int IdMaxLength = 100;
    public const int KeyMaxLength = 100;
    public const int UrlMaxLength = 2000;
    public const int StatusMaxLength = 100;
}

/// <summary>
/// A work item sent to another team's tracker. It holds the exact text the sender approved, and that is all the
/// integration gets: it never reads the work item.
/// </summary>
[Audited("servicedesk.escalation")]
public sealed class Escalation(Guid id, Guid workItemId, Guid destinationId, string title, string description, Guid requestedById, DateTimeOffset requestedAt)
{
    public const int TitleMaxLength = WorkItem.TitleMaxLength;

    /// <summary>Below the 32,767 characters a Jira text field holds, with room for what the integration adds.</summary>
    public const int DescriptionMaxLength = 20_000;
    public const int ProblemMaxLength = 500;

    public Guid Id { get; private init; } = id;

    public Guid WorkItemId { get; private init; } = workItemId;

    public Guid DestinationId { get; private init; } = destinationId;

    public string Title { get; private init; } = title;

    public string Description { get; private init; } = description;

    public Guid RequestedById { get; private init; } = requestedById;

    public DateTimeOffset RequestedAt { get; private init; } = requestedAt;

    public EscalationStatus Status { get; private set; } = EscalationStatus.Pending;

    public string? Problem { get; private set; }

    public string? IssueId { get; private set; }

    public string? IssueKey { get; private set; }

    public string? IssueUrl { get; private set; }

    public string? IssueStatus { get; private set; }

    public EscalatedIssueState? IssueState { get; private set; }

    /// <summary>When the issue was first reported or its status last changed, as far as Noetrum knows.</summary>
    public DateTimeOffset? IssueChangedAt { get; private set; }

    /// <summary>Postgres <c>xmin</c>: withdrawing and delivering at the same moment can't overwrite each other.</summary>
    public ulong Version { get; private set; }

    public EscalatedIssue? Issue => IssueId is null ? null : new(IssueId, IssueKey!, IssueUrl!, IssueStatus!, IssueState!.Value);

    /// <summary>
    /// Records the issue as it is now. Accepted even for a withdrawn escalation: if the issue was made anyway, people
    /// need to know.
    /// </summary>
    /// <returns>Whether anything changed.</returns>
    public bool Report(EscalatedIssue issue, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(issue);
        if (Status == EscalationStatus.Sent && Issue == issue)
        {
            return false;
        }

        if (IssueStatus != issue.Status || IssueState != issue.State)
        {
            IssueChangedAt = now;
        }

        (Status, Problem) = (EscalationStatus.Sent, null);
        (IssueId, IssueKey, IssueUrl, IssueStatus, IssueState) = (issue.Id, issue.Key, issue.Url, issue.Status, issue.State);
        return true;
    }

    public void Fail(string problem) =>
        (Status, Problem) = (EscalationStatus.Failed, problem.Length > ProblemMaxLength ? problem[..ProblemMaxLength] : problem);

    public void Cancel() => Status = EscalationStatus.Cancelled;
}
