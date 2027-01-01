using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>When a recurring ticket is created.</summary>
/// <param name="Every">Every this many days, weeks or months (1 to 99), counted from <paramref name="StartsOn"/>.</param>
/// <param name="Time"><c>HH:mm</c>, by the clocks of the time zone.</param>
/// <param name="TimeZone">IANA time zone id, e.g. <c>Europe/London</c> or <c>UTC</c>.</param>
/// <param name="StartsOn">The first day it can be created on.</param>
/// <param name="EndsOn">The last one. Left out, it goes on until it's turned off.</param>
/// <param name="Weekdays">Weekly: on these days. Monthly, with <paramref name="WeekOfMonth"/>: this one day.</param>
/// <param name="DayOfMonth">Monthly: 1 to 31. In a shorter month, its last day.</param>
/// <param name="WeekOfMonth">Monthly, instead of a day: the first (1) to fourth (4) or last (-1) such weekday of the month.</param>
public sealed record RecurrenceDto(
    RecurrenceUnit Unit,
    int Every,
    string Time,
    string TimeZone,
    DateOnly StartsOn,
    DateOnly? EndsOn = null,
    IReadOnlyList<DayOfWeek>? Weekdays = null,
    int? DayOfMonth = null,
    int? WeekOfMonth = null);

/// <param name="Ticket">What to create, as for creating a work item, without dates: they'd be the same every time. The requester is you when left out.</param>
/// <param name="DueAfterDays">For types with a due date: due this many days after it's created.</param>
/// <param name="SkipWhileOpen">Create none while the last one is still open.</param>
public sealed record SaveRecurringTicketRequest(
    string Name, CreateWorkItemRequest Ticket, RecurrenceDto Recurrence, bool IsEnabled = true, int? DueAfterDays = null, bool SkipWhileOpen = false);

/// <param name="NextRunAt">Null when it's off or over.</param>
/// <param name="LastTicket">The newest one, when you can read it.</param>
/// <param name="LastProblem">Why the last turn created no ticket.</param>
/// <param name="Etag">Send as <c>If-Match</c> to change or delete it.</param>
public sealed record RecurringTicketDto(
    Guid Id, string Name, bool IsEnabled, CreateWorkItemRequest Ticket, PersonRefDto Requester, GroupRefDto? AssignmentGroup, RecurrenceDto Recurrence, int? DueAfterDays,
    bool SkipWhileOpen, DateTimeOffset? NextRunAt, DateTimeOffset? LastRunAt, WorkItemSummary? LastTicket, string? LastProblem, string Etag);

/// <summary>
/// Tickets created on a schedule (<c>workitems.schedule</c>). A schedule can only hold a ticket its author could create
/// by hand, so it gives no way around the limits on requesters and assignment.
/// </summary>
public sealed partial class RecurringTicketService(
    ServiceDeskDbContext db,
    WorkItemService workItems,
    IDirectory directory,
    ICurrentPerson currentPerson,
    ICurrentCaller currentCaller,
    TimeProvider timeProvider,
    ILogger<RecurringTicketService> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private static readonly WorkItemError Missing = WorkItemError.Missing("This recurring ticket doesn't exist.");
    private static readonly WorkItemError Changed = WorkItemError.PreconditionFailedBecause("Someone else changed this recurring ticket. Load it again and retry.");

    public async Task<IReadOnlyList<RecurringTicketDto>> ListAsync(CancellationToken cancellationToken) =>
        await ToDtosAsync(await db.RecurringTickets.AsNoTracking().OrderBy(r => r.Name).Take(RecurringTicket.MaxCount + 1).ToListAsync(cancellationToken), cancellationToken);

    public async Task<WorkItemResult<RecurringTicketDto>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.RecurringTickets.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken) is { } recurring
            ? (await ToDtosAsync([recurring], cancellationToken))[0]
            : Missing;

    public async Task<WorkItemResult<RecurringTicketDto>> CreateAsync(SaveRecurringTicketRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await db.RecurringTickets.CountAsync(cancellationToken) >= RecurringTicket.MaxCount)
        {
            return WorkItemError.Conflict($"There can be at most {RecurringTicket.MaxCount} recurring tickets. Delete one first.");
        }

        var now = timeProvider.GetUtcNow();
        var recurring = new RecurringTicket(OrderedIds.Next(now), now);
        if (await WriteAsync(recurring, request, now, cancellationToken) is { } error)
        {
            return error;
        }

        var state = new RecurringTicketState(recurring.Id);
        state.Plan(recurring.IsEnabled ? recurring.Recurrence.Next(now) : null);
        db.RecurringTickets.Add(recurring);
        db.RecurringTicketStates.Add(state);
        return await SaveAsync(recurring, state, cancellationToken);
    }

    public async Task<WorkItemResult<RecurringTicketDto>> UpdateAsync(Guid id, SaveRecurringTicketRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (found.Value is not { } recurring)
        {
            return found.Error!;
        }

        var now = timeProvider.GetUtcNow();
        if (await WriteAsync(recurring, request, now, cancellationToken) is { } error)
        {
            return error;
        }

        var state = await db.RecurringTicketStates.SingleAsync(s => s.RecurringTicketId == id, cancellationToken);
        state.Plan(recurring.IsEnabled ? recurring.Recurrence.Next(now) : null);
        return await SaveAsync(recurring, state, cancellationToken);
    }

    public async Task<WorkItemError?> DeleteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var found = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (found.Value is not { } recurring)
        {
            return found.Error;
        }

        db.RecurringTickets.Remove(recurring);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed;
        }

        LogDeleted(logger, id);
        return null;
    }

    /// <summary>The request a turn of this recurring ticket creates, due from that moment.</summary>
    internal static CreateWorkItemRequest TicketOf(RecurringTicket recurring, DateTimeOffset now)
    {
        var ticket = recurring.Ticket.Deserialize<CreateWorkItemRequest>(Json)!;
        return recurring.DueAfterDays is { } days ? ticket with { DueAt = now.AddDays(days) } : ticket;
    }

    private async Task<WorkItemError?> WriteAsync(RecurringTicket recurring, SaveRecurringTicketRequest request, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > RecurringTicket.NameMaxLength || request.Name.Any(char.IsControl))
        {
            errors["name"] = [$"A name is required, of at most {RecurringTicket.NameMaxLength} characters."];
        }

        if (request.DueAfterDays is < 0 or > RecurringTicket.MaxDueAfterDays)
        {
            errors["dueAfterDays"] = [$"Choose 0 to {RecurringTicket.MaxDueAfterDays} days, or leave it out."];
        }

        var recurrence = Read(request.Recurrence, errors);
        if (request.Ticket is not { } ticket)
        {
            errors["ticket"] = ["Say what to create."];
            return WorkItemError.Invalid(errors);
        }

        if (ticket.DueAt is not null || ticket.PlannedStartAt is not null || ticket.PlannedEndAt is not null)
        {
            errors["ticket"] = ["Leave out dates: they'd be the same on every ticket. Use dueAfterDays for when it's due."];
        }

        if (errors.Count > 0)
        {
            return WorkItemError.Invalid(errors);
        }

        if (!(await currentCaller.GetAsync(cancellationToken)).Permissions.Has(CorePermissions.WorkItemsCreate))
        {
            return WorkItemError.Forbidden("You can only schedule work items you may create yourself. This requires workitems.create.");
        }

        if ((ticket.RequesterId ?? (await currentPerson.GetAsync(cancellationToken))?.Id) is not { } requester)
        {
            return WorkItemError.Forbidden("The caller has no person record.");
        }

        recurring.Name = request.Name.Trim();
        recurring.IsEnabled = request.IsEnabled;
        recurring.Ticket = JsonSerializer.SerializeToNode(ticket with { RequesterId = requester }, Json)!.AsObject();
        recurring.Recurrence = recurrence!;
        recurring.DueAfterDays = request.DueAfterDays;
        recurring.SkipWhileOpen = request.SkipWhileOpen;
        return await workItems.CheckNewAsync(TicketOf(recurring, now), cancellationToken);
    }

    private static Recurrence? Read(RecurrenceDto? r, Dictionary<string, string[]> errors)
    {
        if (r is null)
        {
            errors["recurrence"] = ["Say when to create it."];
            return null;
        }

        var before = errors.Count;
        var weekdays = (r.Weekdays ?? []).Distinct().ToList();
        if (!Enum.IsDefined(r.Unit))
        {
            errors["recurrence.unit"] = ["Repeat by day, week or month."];
        }

        if (r.Every is < 1 or > Recurrence.MaxEvery)
        {
            errors["recurrence.every"] = [$"Repeat every 1 to {Recurrence.MaxEvery} days, weeks or months."];
        }

        if (!TimeOnly.TryParseExact(r.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            errors["recurrence.time"] = ["Use a time such as 08:00."];
        }

        if (!LocalDays.IsIanaZone(r.TimeZone))
        {
            errors["recurrence.timeZone"] = ["Use an IANA time zone id this server knows, such as Europe/London, America/New_York or UTC."];
        }

        if (r.StartsOn < Recurrence.EarliestDay || r.StartsOn > Recurrence.LatestDay)
        {
            errors["recurrence.startsOn"] = ["Choose a day between 2000 and 2100."];
        }

        if (r.EndsOn < r.StartsOn || r.EndsOn > Recurrence.LatestDay)
        {
            errors["recurrence.endsOn"] = ["The last day can't be before the first one, or after 2100."];
        }

        if (weekdays.Any(d => !Enum.IsDefined(d)))
        {
            errors["recurrence.weekdays"] = ["Use days of the week, such as Monday."];
        }
        else if (r.Unit == RecurrenceUnit.Week && weekdays.Count == 0)
        {
            errors["recurrence.weekdays"] = ["Choose at least one day of the week."];
        }
        else if (r.Unit == RecurrenceUnit.Month && r.WeekOfMonth is not null && weekdays.Count != 1)
        {
            errors["recurrence.weekdays"] = ["Choose the one weekday it's created on."];
        }
        else if (weekdays.Count > 0 && (r.Unit == RecurrenceUnit.Day || (r.Unit == RecurrenceUnit.Month && r.WeekOfMonth is null)))
        {
            errors["recurrence.weekdays"] = ["Weekdays are for repeating by week, or monthly with weekOfMonth."];
        }

        if (r.Unit == RecurrenceUnit.Month)
        {
            if (r.DayOfMonth is null == r.WeekOfMonth is null)
            {
                errors["recurrence.dayOfMonth"] = ["Choose a day of the month, or which weekday of the month."];
            }
            else if (r.DayOfMonth is < 1 or > 31)
            {
                errors["recurrence.dayOfMonth"] = ["Choose a day from 1 to 31. Shorter months use their last day."];
            }
            else if (r.WeekOfMonth is not (null or Recurrence.LastWeek or (>= 1 and <= 4)))
            {
                errors["recurrence.weekOfMonth"] = ["Choose the first (1) to fourth (4) or the last (-1) such weekday."];
            }
        }
        else if (r.DayOfMonth is not null || r.WeekOfMonth is not null)
        {
            errors["recurrence.dayOfMonth"] = ["Days of the month are for repeating by month."];
        }

        return errors.Count > before
            ? null
            : new Recurrence
            {
                Unit = r.Unit,
                Every = r.Every,
                Time = time,
                TimeZone = r.TimeZone,
                StartsOn = r.StartsOn,
                EndsOn = r.EndsOn,
                Weekdays = [.. weekdays.Order()],
                DayOfMonth = r.DayOfMonth,
                WeekOfMonth = r.WeekOfMonth,
            };
    }

    private async Task<WorkItemResult<RecurringTicket>> FindForWriteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return WorkItemError.PreconditionRequired;
        }

        if (await db.RecurringTickets.SingleOrDefaultAsync(r => r.Id == id, cancellationToken) is not { } recurring)
        {
            return Missing;
        }

        return EntityTag.TryParse(ifMatch, out var expected) && expected == recurring.Version ? recurring : Changed;
    }

    private async Task<WorkItemResult<RecurringTicketDto>> SaveAsync(RecurringTicket recurring, RecurringTicketState state, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed;
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return WorkItemError.Invalid("name", "Another recurring ticket has this name.");
        }

        LogSaved(logger, recurring.Id, recurring.IsEnabled, state.NextRunAt);
        return (await ToDtosAsync([recurring], cancellationToken))[0];
    }

    private async Task<IReadOnlyList<RecurringTicketDto>> ToDtosAsync(List<RecurringTicket> recurring, CancellationToken cancellationToken)
    {
        var ids = recurring.Select(r => r.Id).ToList();
        var states = await db.RecurringTicketStates.AsNoTracking().Where(s => ids.Contains(s.RecurringTicketId)).ToDictionaryAsync(s => s.RecurringTicketId, cancellationToken);
        var tickets = recurring.ToDictionary(r => r.Id, r => r.Ticket.Deserialize<CreateWorkItemRequest>(Json)!);
        var people = await directory.GetPeopleAsync([.. tickets.Values.Select(t => t.RequesterId!.Value).Distinct()], cancellationToken);
        var groups = await directory.GetGroupsAsync([.. tickets.Values.Where(t => t.AssignmentGroupId is not null).Select(t => t.AssignmentGroupId!.Value).Distinct()], cancellationToken);
        var created = (await workItems.GetReadableAsync([.. states.Values.Where(s => s.LastWorkItemId is not null).Select(s => s.LastWorkItemId!.Value)], cancellationToken)).ToDictionary(w => w.Id);
        return
        [
            .. recurring.Select(r =>
            {
                var (ticket, state) = (tickets[r.Id], states.GetValueOrDefault(r.Id));
                var requester = ticket.RequesterId!.Value;
                return new RecurringTicketDto(
                    r.Id, r.Name, r.IsEnabled, ticket,
                    new PersonRefDto(requester, people.GetValueOrDefault(requester)?.DisplayName ?? "Unknown person"),
                    ticket.AssignmentGroupId is not { } g ? null : groups.TryGetValue(g, out var group) ? new GroupRefDto(g, group.Key, group.Name) : new GroupRefDto(g, "unknown", "Unknown group"),
                    ToDto(r.Recurrence), r.DueAfterDays, r.SkipWhileOpen, state?.NextRunAt, state?.LastRunAt,
                    state?.LastWorkItemId is { } last ? created.GetValueOrDefault(last) : null, state?.LastProblem, EntityTag.Format(r.Version));
            }),
        ];
    }

    private static RecurrenceDto ToDto(Recurrence r) =>
        new(r.Unit, r.Every, r.Time.ToString("HH:mm", CultureInfo.InvariantCulture), r.TimeZone, r.StartsOn, r.EndsOn, r.Weekdays, r.DayOfMonth, r.WeekOfMonth);

    [LoggerMessage(EventId = 4240, Level = LogLevel.Information, Message = "Recurring ticket {RecurringTicketId} saved (enabled: {IsEnabled}); next at {NextRunAt}")]
    private static partial void LogSaved(ILogger logger, Guid recurringTicketId, bool isEnabled, DateTimeOffset? nextRunAt);

    [LoggerMessage(EventId = 4241, Level = LogLevel.Information, Message = "Recurring ticket {RecurringTicketId} deleted")]
    private static partial void LogDeleted(ILogger logger, Guid recurringTicketId);
}
