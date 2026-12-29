using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Sending work items to another team's tracker, for people. Seeing a work item's escalations needs
/// <c>workitems.read_internal</c> on it; sending and withdrawing need <c>workitems.escalate</c> on it. The integration's
/// side is in <see cref="EscalationDeliveryService"/>.
/// </summary>
public sealed partial class EscalationService(
    ServiceDeskDbContext db,
    WorkItemService workItems,
    IDirectory directory,
    TimeProvider timeProvider,
    ILogger<EscalationService> logger)
{
    public const int MaxPerWorkItem = 20;

    private static readonly WorkItemError EscalationNotFound = WorkItemError.Missing("Escalation not found.");

    public async Task<IReadOnlyList<EscalationDestinationDto>> ListDestinationsAsync(CancellationToken cancellationToken) =>
        await db.EscalationDestinations.AsNoTracking()
            .Where(d => d.IsActive)
            .OrderBy(d => d.Name).ThenBy(d => d.Id)
            .Select(d => new EscalationDestinationDto(d.Id, d.Name))
            .ToListAsync(cancellationToken);

    public async Task<WorkItemResult<IReadOnlyList<EscalationDto>>> ListAsync(Guid workItemId, CancellationToken cancellationToken)
    {
        if (!await MayAsync(workItemId, CorePermissions.WorkItemsReadInternal, cancellationToken))
        {
            return WorkItemError.NotFound;
        }

        var found = await db.Escalations.AsNoTracking()
            .Where(e => e.WorkItemId == workItemId)
            .OrderByDescending(e => e.Id)
            .ToListAsync(cancellationToken);
        return new WorkItemResult<IReadOnlyList<EscalationDto>>(await ToDtosAsync(found, cancellationToken), null);
    }

    public async Task<WorkItemResult<EscalationDto>> SendAsync(Guid workItemId, EscalateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await MayAsync(workItemId, CorePermissions.WorkItemsEscalate, cancellationToken))
        {
            return WorkItemError.NotFound;
        }

        if ((await workItems.GetActorAsync(cancellationToken)).PersonId is not { } me)
        {
            return WorkItemError.Forbidden("The caller has no person record.");
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        // One line: other systems refuse line breaks in a title.
        var title = LineBreaks().Replace(request.Title?.Trim() ?? string.Empty, " ");
        if (title.Length is 0 or > Escalation.TitleMaxLength)
        {
            errors["title"] = [$"Give it a title of at most {Escalation.TitleMaxLength} characters."];
        }

        var description = request.Description?.Trim() ?? string.Empty;
        if (description.Length > Escalation.DescriptionMaxLength)
        {
            errors["description"] = [$"The description can be at most {Escalation.DescriptionMaxLength} characters."];
        }

        if (request.DestinationId is not { } destinationId || !await db.EscalationDestinations.AnyAsync(d => d.Id == destinationId && d.IsActive, cancellationToken))
        {
            errors["destinationId"] = ["Choose where to send it."];
            return WorkItemError.Invalid(errors);
        }

        if (errors.Count > 0)
        {
            return WorkItemError.Invalid(errors);
        }

        if (await db.Escalations.CountAsync(e => e.WorkItemId == workItemId, cancellationToken) >= MaxPerWorkItem)
        {
            return WorkItemError.Conflict($"A work item can be escalated at most {MaxPerWorkItem} times.");
        }

        var now = timeProvider.GetUtcNow();
        var escalation = new Escalation(OrderedIds.Next(now), workItemId, destinationId, title, description, me, now);
        db.Escalations.Add(escalation);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return WorkItemError.Conflict("This work item is already waiting to be sent there.");
        }

        LogRequested(logger, workItemId, destinationId, escalation.Id);
        return (await ToDtosAsync([escalation], cancellationToken))[0];
    }

    /// <summary>Withdraws an escalation that hasn't been delivered yet.</summary>
    public async Task<WorkItemResult<EscalationDto>> CancelAsync(Guid workItemId, Guid escalationId, CancellationToken cancellationToken)
    {
        if (!await MayAsync(workItemId, CorePermissions.WorkItemsEscalate, cancellationToken))
        {
            return WorkItemError.NotFound;
        }

        var escalation = await db.Escalations.SingleOrDefaultAsync(e => e.Id == escalationId && e.WorkItemId == workItemId, cancellationToken);
        if (escalation is null)
        {
            return EscalationNotFound;
        }

        if (escalation.Status != EscalationStatus.Pending)
        {
            return WorkItemError.Conflict("Only an escalation that's still waiting can be withdrawn.");
        }

        escalation.Cancel();
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return WorkItemError.Conflict("It was delivered just now, so it can't be withdrawn.");
        }

        LogCancelled(logger, escalationId, workItemId);
        return (await ToDtosAsync([escalation], cancellationToken))[0];
    }

    /// <summary>Whether the caller can read the item and holds <paramref name="permission"/> on it.</summary>
    private async Task<bool> MayAsync(Guid workItemId, string permission, CancellationToken cancellationToken)
    {
        var actor = await workItems.GetActorAsync(cancellationToken);
        return await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .Where(WorkItemAccess.Filter(actor, permission))
            .AnyAsync(w => w.Id == workItemId, cancellationToken);
    }

    private async Task<IReadOnlyList<EscalationDto>> ToDtosAsync(IReadOnlyList<Escalation> escalations, CancellationToken cancellationToken)
    {
        var destinationIds = escalations.Select(e => e.DestinationId).Distinct().ToList();
        var destinations = await db.EscalationDestinations.AsNoTracking().Where(d => destinationIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Name, cancellationToken);
        var people = await directory.GetPeopleAsync([.. escalations.Select(e => e.RequestedById).Distinct()], cancellationToken);
        return [.. escalations.Select(e => new EscalationDto(
            e.Id,
            destinations[e.DestinationId],
            e.Status,
            e.Title,
            e.Description,
            people.TryGetValue(e.RequestedById, out var person) ? person.DisplayName : "Unknown person",
            e.RequestedAt,
            e.Problem,
            e.Issue is { } issue ? new EscalatedIssueDto(issue.Key, issue.Url, issue.Status, issue.State, e.IssueChangedAt!.Value) : null))];
    }

    [GeneratedRegex(@"[\p{Cc}\u2028\u2029]+")]
    private static partial Regex LineBreaks();

    [LoggerMessage(EventId = 4400, Level = LogLevel.Information, Message = "Work item {WorkItemId} is to be sent to destination {DestinationId} as escalation {EscalationId}")]
    private static partial void LogRequested(ILogger logger, Guid workItemId, Guid destinationId, Guid escalationId);

    [LoggerMessage(EventId = 4401, Level = LogLevel.Information, Message = "Withdrew escalation {EscalationId} of work item {WorkItemId}")]
    private static partial void LogCancelled(ILogger logger, Guid escalationId, Guid workItemId);
}
