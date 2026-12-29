using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Escalations as the integration that delivers them sees them. An integration only reaches escalations sent to its own
/// destinations, and gets their text rather than access to work items.
/// </summary>
public sealed partial class EscalationDeliveryService(
    ServiceDeskDbContext db,
    WorkItemService workItems,
    ICurrentCaller currentCaller,
    TimeProvider timeProvider,
    ILogger<EscalationDeliveryService> logger)
{
    public const int MaxDestinations = 50;
    public const int PendingPageSize = 50;
    public const int TrackedPageSize = 100;

    /// <summary>How long a finished issue is still watched, in case it's reopened.</summary>
    public static readonly TimeSpan WatchAfterDone = TimeSpan.FromDays(30);

    private static readonly WorkItemError EscalationNotFound = WorkItemError.Missing("Escalation not found.");

    /// <summary>Replaces the calling integration's destinations. Ones left out are no longer offered.</summary>
    public async Task<WorkItemResult<IReadOnlyList<EscalationDestinationDto>>> OfferAsync(OfferDestinationsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (clientId, refusal) = await ClientAsync(cancellationToken);
        if (clientId is null)
        {
            return refusal!;
        }

        if (request.Destinations is not { } offered || offered.Count > MaxDestinations)
        {
            return WorkItemError.Invalid("destinations", $"Send a list of at most {MaxDestinations} destinations.");
        }

        for (var i = 0; i < offered.Count; i++)
        {
            if (offered[i]?.Key is not { } key || !KeyFormat().IsMatch(key))
            {
                return WorkItemError.Invalid($"destinations[{i}].key", $"A key is 1-{EscalationDestination.KeyMaxLength} letters, digits, '.', '_' or '-'.");
            }

            if (!IsText(offered[i].Name, EscalationDestination.NameMaxLength))
            {
                return WorkItemError.Invalid($"destinations[{i}].name", $"Give it a name of at most {EscalationDestination.NameMaxLength} characters.");
            }
        }

        if (offered.DistinctBy(d => d.Key, StringComparer.Ordinal).Count() != offered.Count)
        {
            return WorkItemError.Invalid("destinations", "Each destination needs its own key.");
        }

        var known = await db.EscalationDestinations.Where(d => d.ClientId == clientId).ToListAsync(cancellationToken);
        foreach (var gone in known.Where(d => d.IsActive && offered.All(o => o.Key != d.Key)))
        {
            gone.Withdraw();
        }

        foreach (var destination in offered)
        {
            if (known.Find(d => d.Key == destination.Key) is { } existing)
            {
                existing.Offer(destination.Name!);
            }
            else
            {
                db.EscalationDestinations.Add(new EscalationDestination(OrderedIds.Next(timeProvider.GetUtcNow()), clientId, destination.Key!, destination.Name!));
            }
        }

        int changes;
        try
        {
            changes = await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return WorkItemError.Conflict("The destinations are being changed by another request. Try again.");
        }

        if (changes > 0)
        {
            LogOffered(logger, clientId, offered.Count);
        }

        return await db.EscalationDestinations.AsNoTracking()
            .Where(d => d.ClientId == clientId && d.IsActive)
            .OrderBy(d => d.Name).ThenBy(d => d.Id)
            .Select(d => new EscalationDestinationDto(d.Id, d.Name))
            .ToListAsync(cancellationToken);
    }

    /// <summary>What the calling integration has yet to deliver, oldest first.</summary>
    public async Task<WorkItemResult<IReadOnlyList<PendingEscalationDto>>> ListPendingAsync(CancellationToken cancellationToken)
    {
        var (clientId, refusal) = await ClientAsync(cancellationToken);
        if (clientId is null)
        {
            return refusal!;
        }

        var pending = await (
            from escalation in db.Escalations.AsNoTracking()
            join destination in db.EscalationDestinations on escalation.DestinationId equals destination.Id
            join item in db.WorkItems on escalation.WorkItemId equals item.Id
            where destination.ClientId == clientId && destination.IsActive && escalation.Status == EscalationStatus.Pending
            orderby escalation.Id
            select new { escalation, destination.Key, item.CoreTypeKey, item.Number })
            .Take(PendingPageSize)
            .ToListAsync(cancellationToken);
        return pending.ConvertAll(p => new PendingEscalationDto(
            p.escalation.Id, p.Key, p.escalation.WorkItemId, WorkItem.FormatNumber(p.CoreTypeKey, p.Number), p.escalation.Title, p.escalation.Description, p.escalation.RequestedAt));
    }

    /// <summary>The issues the calling integration should keep up to date: all but those finished or gone for <see cref="WatchAfterDone"/>.</summary>
    public async Task<WorkItemResult<TrackedEscalationPage>> ListTrackedAsync(Guid? after, CancellationToken cancellationToken)
    {
        var (clientId, refusal) = await ClientAsync(cancellationToken);
        if (clientId is null)
        {
            return refusal!;
        }

        var finishedSince = timeProvider.GetUtcNow() - WatchAfterDone;
        var tracked =
            from escalation in db.Escalations.AsNoTracking()
            join destination in db.EscalationDestinations on escalation.DestinationId equals destination.Id
            where destination.ClientId == clientId && escalation.Status == EscalationStatus.Sent
                && ((escalation.IssueState != EscalatedIssueState.Done && escalation.IssueState != EscalatedIssueState.Missing) || escalation.IssueChangedAt >= finishedSince)
            select new { escalation, destination.Key };
        if (after is { } cursor)
        {
            tracked = tracked.Where(t => t.escalation.Id.CompareTo(cursor) > 0);
        }

        var page = await tracked.OrderBy(t => t.escalation.Id).Take(TrackedPageSize + 1).ToListAsync(cancellationToken);
        var items = page.Take(TrackedPageSize)
            .Select(t => (t.escalation.Id, t.Key, Issue: t.escalation.Issue!))
            .Select(t => new TrackedEscalationDto(t.Id, t.Key, t.Issue.Id, t.Issue.Key, t.Issue.Url, t.Issue.Status, t.Issue.State))
            .ToList();
        return new TrackedEscalationPage(items, page.Count > TrackedPageSize ? items[^1].Id : null);
    }

    /// <summary>Records the issue made for an escalation, or its current status. Finishing leaves an internal note, which tells the assignee.</summary>
    public async Task<WorkItemError?> ReportIssueAsync(Guid escalationId, ReportIssueRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        Check("issueId", request.IssueId, EscalatedIssue.IdMaxLength);
        Check("key", request.Key, EscalatedIssue.KeyMaxLength);
        Check("status", request.Status, EscalatedIssue.StatusMaxLength);
        if (request.Url is not { Length: <= EscalatedIssue.UrlMaxLength } || !Uri.TryCreate(request.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
        {
            errors["url"] = ["Send the issue's https address."];
        }

        if (request.State is not { } state || !Enum.IsDefined(state))
        {
            errors["state"] = ["State must be ToDo, InProgress, Done or Missing."];
        }

        if (errors.Count > 0)
        {
            return WorkItemError.Invalid(errors);
        }

        var (escalation, destination, refusal) = await FindAsync(escalationId, cancellationToken);
        if (escalation is null)
        {
            return refusal;
        }

        var wasDone = escalation.IssueState == EscalatedIssueState.Done;
        var issue = new EscalatedIssue(request.IssueId!, request.Key!, request.Url!, request.Status!, request.State!.Value);
        if (!escalation.Report(issue, timeProvider.GetUtcNow()))
        {
            return null;
        }

        var note = issue.State == EscalatedIssueState.Done && !wasDone ? $"{issue.Key} at {destination} is finished: {issue.Status}." : null;
        var error = await SaveAsync(escalation, note, cancellationToken);
        if (error is null)
        {
            LogReported(logger, escalationId, issue.Key, issue.State);
        }

        return error;

        void Check(string field, string? value, int maxLength)
        {
            if (!IsText(value, maxLength))
            {
                errors[field] = [$"Send 1-{maxLength} characters without line breaks."];
            }
        }
    }

    /// <summary>Records that the other system refused an escalation for good, with an internal note saying why.</summary>
    public async Task<WorkItemError?> ReportFailureAsync(Guid escalationId, ReportEscalationFailureRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Problem))
        {
            return WorkItemError.Invalid("problem", "Say what went wrong.");
        }

        var (escalation, destination, refusal) = await FindAsync(escalationId, cancellationToken);
        if (escalation is null)
        {
            return refusal;
        }

        if (escalation.Status != EscalationStatus.Pending)
        {
            return WorkItemError.Conflict("Only an escalation that's still waiting can fail.");
        }

        escalation.Fail(request.Problem.Trim());
        var error = await SaveAsync(escalation, $"This couldn't be sent to {destination}: {escalation.Problem}", cancellationToken);
        if (error is null)
        {
            LogFailed(logger, escalationId);
        }

        return error;
    }

    /// <summary>Saves the escalation, together with a note when there's news for the people working the item.</summary>
    private async Task<WorkItemError?> SaveAsync(Escalation escalation, string? news, CancellationToken cancellationToken)
    {
        try
        {
            if (news is null)
            {
                await db.SaveChangesAsync(cancellationToken);
                return null;
            }

            if ((await workItems.GetActorAsync(cancellationToken)).PersonId is not { } me)
            {
                return WorkItemError.Forbidden("The caller has no person record.");
            }

            var now = timeProvider.GetUtcNow();
            var typeKey = await db.WorkItems.Where(w => w.Id == escalation.WorkItemId).Select(w => w.TypeKey).SingleAsync(cancellationToken);
            var note = Note.ByPerson(OrderedIds.Next(now), escalation.WorkItemId, news, NoteVisibility.Internal, me, now);
            return (await workItems.SaveNoteAsync(note, typeKey, cause: null, cancellationToken)).Error;
        }
        catch (DbUpdateConcurrencyException)
        {
            return WorkItemError.Conflict("The escalation changed at the same moment. Try again.");
        }
    }

    private async Task<(Escalation? Escalation, string? Destination, WorkItemError? Refusal)> FindAsync(Guid escalationId, CancellationToken cancellationToken)
    {
        var (clientId, refusal) = await ClientAsync(cancellationToken);
        if (clientId is null)
        {
            return (null, null, refusal);
        }

        var found = await (
            from escalation in db.Escalations
            join destination in db.EscalationDestinations on escalation.DestinationId equals destination.Id
            where escalation.Id == escalationId && destination.ClientId == clientId
            select new { escalation, destination.Name }).SingleOrDefaultAsync(cancellationToken);
        return found is null ? (null, null, EscalationNotFound) : (found.escalation, found.Name, null);
    }

    private async Task<(string? ClientId, WorkItemError? Refusal)> ClientAsync(CancellationToken cancellationToken)
    {
        var caller = await currentCaller.GetAsync(cancellationToken);
        return caller.IsServicePrincipal && caller.ClientId is { Length: > 0 and <= ExternalRef.SourceMaxLength } clientId
            ? (clientId, null)
            : (null, WorkItemError.Forbidden("Escalations are delivered by integrations: call with an integration client's token or API key."));
    }

    private static bool IsText(string? value, int maxLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength && !value.Any(char.IsControl);

    [GeneratedRegex(@"\A[A-Za-z0-9._-]{1,64}\z")]
    private static partial Regex KeyFormat();

    [LoggerMessage(EventId = 4410, Level = LogLevel.Information, Message = "Integration {ClientId} changed its escalation destinations; it offers {Count}")]
    private static partial void LogOffered(ILogger logger, string clientId, int count);

    [LoggerMessage(EventId = 4411, Level = LogLevel.Information, Message = "Escalation {EscalationId} is issue {IssueKey}, now {State}")]
    private static partial void LogReported(ILogger logger, Guid escalationId, string issueKey, EscalatedIssueState state);

    [LoggerMessage(EventId = 4412, Level = LogLevel.Warning, Message = "Escalation {EscalationId} was refused by its destination")]
    private static partial void LogFailed(ILogger logger, Guid escalationId);
}
