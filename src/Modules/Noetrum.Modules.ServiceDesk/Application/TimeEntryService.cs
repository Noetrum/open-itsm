using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="CanRemove">It's yours, and you may still log time on the item.</param>
public sealed record TimeEntryDto(Guid Id, PersonRefDto Person, int Minutes, DateOnly WorkedOn, string? Comment, bool CanRemove);

/// <param name="CanLog">Whether you may add time to the item.</param>
/// <param name="TotalMinutes">Null without workitems.read_internal on the item.</param>
/// <param name="Entries">Newest day first. Null without workitems.read_internal on the item.</param>
public sealed record WorkItemTimeDto(bool CanLog, long? TotalMinutes, IReadOnlyList<TimeEntryDto>? Entries);

/// <param name="Minutes">1 to 1,440.</param>
/// <param name="WorkedOn">Today when left out (in the time zone the X-Time-Zone header names), and at most a year ago.</param>
/// <param name="Comment">What was done, in at most 500 characters.</param>
public sealed record LogTimeRequest(int Minutes, DateOnly? WorkedOn = null, string? Comment = null);

/// <summary>
/// Time spent on work items. Logging it takes <c>workitems.log_time</c> on the item, always for yourself, and seeing it
/// <c>workitems.read_internal</c>, so requesters don't.
/// </summary>
public sealed partial class TimeEntryService(
    ServiceDeskDbContext db,
    WorkItemService workItems,
    IDirectory directory,
    ICurrentCaller currentCaller,
    TimeProvider timeProvider,
    ILogger<TimeEntryService> logger)
{
    public async Task<WorkItemResult<WorkItemTimeDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await workItems.GetActorAsync(cancellationToken);
        return await ReadAsync(actor, id, cancellationToken) is { } item ? await ToDtoAsync(actor, item, cancellationToken) : WorkItemError.NotFound;
    }

    public async Task<WorkItemResult<WorkItemTimeDto>> LogAsync(Guid id, LogTimeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = await workItems.GetActorAsync(cancellationToken);
        if (await ReadAsync(actor, id, cancellationToken) is not { } item)
        {
            return WorkItemError.NotFound;
        }

        if (!MayLog(actor, item))
        {
            LogDenied(logger, id);
            return WorkItemError.Forbidden("Logging time needs workitems.log_time on this work item.");
        }

        var now = timeProvider.GetUtcNow();
        var today = LocalDays.DayOf(now, (await currentCaller.GetAsync(cancellationToken)).TimeZone);
        var day = request.WorkedOn ?? today;
        var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (request.Minutes is < 1 or > TimeEntry.MaxMinutes)
        {
            errors["minutes"] = ["Enter from one minute to 24 hours."];
        }

        if (day > today || day < today.AddDays(-TimeEntry.MaxDaysBack))
        {
            errors["workedOn"] = ["Choose today or a day in the last year."];
        }

        if (comment?.Length > TimeEntry.CommentMaxLength || comment?.Contains('\0', StringComparison.Ordinal) == true)
        {
            errors["comment"] = [$"A comment can have at most {TimeEntry.CommentMaxLength} characters, and no null characters."];
        }

        if (errors.Count > 0)
        {
            return WorkItemError.Invalid(errors);
        }

        // Entries made at the same moment could pass this together and overshoot by a few; it only bounds the list.
        if (await db.TimeEntries.CountAsync(t => t.WorkItemId == id, cancellationToken) >= TimeEntry.MaxPerItem)
        {
            return WorkItemError.Conflict($"A work item can have at most {TimeEntry.MaxPerItem} time entries.");
        }

        var entry = new TimeEntry(OrderedIds.Next(now), id, actor.PersonId!.Value, item.AssignmentGroupId, request.Minutes, day, comment, now);
        db.TimeEntries.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
        LogAdded(logger, entry.Id, entry.Minutes, id);
        return await ToDtoAsync(actor, item, cancellationToken);
    }

    public async Task<WorkItemResult<WorkItemTimeDto>> RemoveAsync(Guid id, Guid entryId, CancellationToken cancellationToken)
    {
        var actor = await workItems.GetActorAsync(cancellationToken);
        if (await ReadAsync(actor, id, cancellationToken) is not { } item)
        {
            return WorkItemError.NotFound;
        }

        var entry = await db.TimeEntries.SingleOrDefaultAsync(t => t.Id == entryId && t.WorkItemId == id, cancellationToken);
        var mine = entry is not null && entry.PersonId == actor.PersonId;
        if (entry is null || (!mine && !MaySee(actor, item)))
        {
            return WorkItemError.Missing("This time entry doesn't exist.");
        }

        if (!mine || !MayLog(actor, item))
        {
            LogDenied(logger, id);
            return WorkItemError.Forbidden("You can only remove time you logged yourself.");
        }

        db.TimeEntries.Remove(entry);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            LogRemoved(logger, entryId, id);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Removed twice at the same moment, which is what was asked for.
            db.ChangeTracker.Clear();
        }

        return await ToDtoAsync(actor, item, cancellationToken);
    }

    private static bool MayLog(Actor actor, WorkItem item) => actor.PersonId is not null && WorkItemAccess.Allows(actor, CorePermissions.WorkItemsLogTime, item);

    private static bool MaySee(Actor actor, WorkItem item) => WorkItemAccess.Allows(actor, CorePermissions.WorkItemsReadInternal, item);

    private async Task<WorkItem?> ReadAsync(Actor actor, Guid id, CancellationToken cancellationToken) =>
        await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken);

    private async Task<WorkItemTimeDto> ToDtoAsync(Actor actor, WorkItem item, CancellationToken cancellationToken)
    {
        var mayLog = MayLog(actor, item);
        if (!MaySee(actor, item))
        {
            return new WorkItemTimeDto(mayLog, null, null);
        }

        var entries = await db.TimeEntries.AsNoTracking()
            .Where(t => t.WorkItemId == item.Id)
            .OrderByDescending(t => t.WorkedOn).ThenByDescending(t => t.Id)
            .ToListAsync(cancellationToken);
        var people = await directory.GetPeopleAsync([.. entries.Select(t => t.PersonId).Distinct()], cancellationToken);
        return new WorkItemTimeDto(
            mayLog,
            entries.Sum(t => (long)t.Minutes),
            [
                .. entries.Select(t => new TimeEntryDto(
                    t.Id, new PersonRefDto(t.PersonId, people.GetValueOrDefault(t.PersonId)?.DisplayName ?? "Unknown person"), t.Minutes, t.WorkedOn, t.Comment,
                    mayLog && t.PersonId == actor.PersonId)),
            ]);
    }

    [LoggerMessage(EventId = 4255, Level = LogLevel.Information, Message = "Time entry {TimeEntryId} of {Minutes} minutes added to work item {WorkItemId}")]
    private static partial void LogAdded(ILogger logger, Guid timeEntryId, int minutes, Guid workItemId);

    [LoggerMessage(EventId = 4256, Level = LogLevel.Information, Message = "Time entry {TimeEntryId} removed from work item {WorkItemId}")]
    private static partial void LogRemoved(ILogger logger, Guid timeEntryId, Guid workItemId);

    [LoggerMessage(EventId = 4257, Level = LogLevel.Warning, Message = "Denied a change to the time logged on work item {WorkItemId}")]
    private static partial void LogDenied(ILogger logger, Guid workItemId);
}
