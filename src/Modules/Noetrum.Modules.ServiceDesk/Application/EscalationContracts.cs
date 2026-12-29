using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>Somewhere a work item can be escalated to.</summary>
public sealed record EscalationDestinationDto(Guid Id, string Name);

/// <param name="Title">What the other team sees as the title. One line.</param>
/// <param name="Description">What the other team sees as the description. Plain text; the integration adds the work item's number and a link.</param>
public sealed record EscalateRequest(Guid? DestinationId, string? Title, string? Description);

/// <param name="Destination">The destination's name.</param>
/// <param name="Problem">Why the other system refused it, when <paramref name="Status"/> is <c>Failed</c>.</param>
/// <param name="Issue">The issue in the other system, once there is one.</param>
public sealed record EscalationDto(
    Guid Id, string Destination, EscalationStatus Status, string Title, string Description, string RequestedBy, DateTimeOffset RequestedAt, string? Problem, EscalatedIssueDto? Issue);

/// <param name="Status">In the other system's words.</param>
/// <param name="ChangedAt">When Noetrum learned of this status.</param>
public sealed record EscalatedIssueDto(string Key, string Url, string Status, EscalatedIssueState State, DateTimeOffset ChangedAt);

/// <param name="Key">The integration's own key for it: letters, digits, '.', '_' and '-'.</param>
/// <param name="Name">What people choose from, such as "Network team (Jira)".</param>
public sealed record OfferedDestination(string? Key, string? Name);

public sealed record OfferDestinationsRequest(IReadOnlyList<OfferedDestination>? Destinations);

/// <summary>An escalation for the calling integration to deliver, with everything it may know about the work item.</summary>
public sealed record PendingEscalationDto(Guid Id, string DestinationKey, Guid WorkItemId, string WorkItemNumber, string Title, string Description, DateTimeOffset RequestedAt);

/// <summary>A delivered escalation whose issue the calling integration should keep an eye on, as last reported.</summary>
public sealed record TrackedEscalationDto(Guid Id, string DestinationKey, string IssueId, string IssueKey, string IssueUrl, string IssueStatus, EscalatedIssueState IssueState);

/// <param name="Next">Pass as <c>after</c> for the next page; null on the last.</param>
public sealed record TrackedEscalationPage(IReadOnlyList<TrackedEscalationDto> Items, Guid? Next);

/// <param name="Url">An https address people can open.</param>
public sealed record ReportIssueRequest(string? IssueId, string? Key, string? Url, string? Status, EscalatedIssueState? State);

public sealed record ReportEscalationFailureRequest(string? Problem);
