using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Sla.Data;
using Noetrum.Modules.Sla.Domain;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.Sla.Application;

/// <summary>Manages business-hours calendars. Every definition is validated before it is saved.</summary>
public sealed partial class SlaCalendarService(SlaDbContext db, TimeProvider timeProvider, ILogger<SlaCalendarService> logger)
{
    public async Task<IReadOnlyList<SlaCalendarDto>> ListAsync(CancellationToken cancellationToken)
    {
        var calendars = await db.Calendars.AsNoTracking().OrderBy(c => c.Key).ToListAsync(cancellationToken);
        return [.. calendars.Select(CalendarDefinition.ToDto)];
    }

    public async Task<VersionedSlaCalendar?> GetAsync(string key, CancellationToken cancellationToken) =>
        await db.Calendars.AsNoTracking().SingleOrDefaultAsync(c => c.Key == key, cancellationToken) is { } calendar
            ? new VersionedSlaCalendar(CalendarDefinition.ToDto(calendar), calendar.Version)
            : null;

    public async Task<SlaResult<VersionedSlaCalendar>> CreateAsync(CreateSlaCalendarRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var definition = CalendarDefinition.From(request);
        if (SlaError.FromChecks([ValidateKey(request.Key), .. definition.Validate()]) is { } invalid)
        {
            return invalid;
        }

        if (await db.Calendars.AnyAsync(c => c.Key == request.Key, cancellationToken))
        {
            return Duplicate(request.Key);
        }

        var calendar = new SlaCalendar(OrderedIds.Next(timeProvider.GetUtcNow()), request.Key, definition.Name, definition.TimeZone);
        definition.ApplyTo(calendar);
        db.Calendars.Add(calendar);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A concurrent create with the same key won the unique index.
            return Duplicate(request.Key);
        }

        LogCreated(logger, calendar.Key, calendar.TimeZone, calendar.AlwaysOpen);
        return new VersionedSlaCalendar(CalendarDefinition.ToDto(calendar), calendar.Version);
    }

    public async Task<SlaResult<VersionedSlaCalendar>> UpdateAsync(string key, UpdateSlaCalendarRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (calendar, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (calendar is null)
        {
            return error ?? SlaError.NotFound(key);
        }

        var definition = CalendarDefinition.From(request);
        if (SlaError.FromChecks(definition.Validate()) is { } invalid)
        {
            return invalid;
        }

        definition.ApplyTo(calendar);
        if (await SaveAsync(key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogUpdated(logger, key, calendar.TimeZone, calendar.AlwaysOpen);
        return new VersionedSlaCalendar(CalendarDefinition.ToDto(calendar), calendar.Version);
    }

    /// <summary>Deletes a calendar no policy or timer uses.</summary>
    public async Task<SlaResult<bool>> DeleteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        var (calendar, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (calendar is null)
        {
            return error ?? SlaError.NotFound(key);
        }

        var id = calendar.Id;
        if (await db.Policies.AnyAsync(p => p.CalendarId == id, cancellationToken)
            || await db.Timers.AnyAsync(t => t.CalendarId == id, cancellationToken))
        {
            return InUse(key);
        }

        db.Calendars.Remove(calendar);
        try
        {
            if (await SaveAsync(key, cancellationToken) is { } conflict)
            {
                return conflict;
            }
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            // A policy or timer started using it after the check above.
            return InUse(key);
        }

        LogDeleted(logger, key);
        return true;
    }

    private async Task<(SlaCalendar? Calendar, SlaError? Error)> FindForWriteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        var calendar = await db.Calendars.SingleOrDefaultAsync(c => c.Key == key, cancellationToken);
        if (calendar is null)
        {
            return (null, SlaError.NotFound($"Calendar '{key}' does not exist."));
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return (null, SlaError.PreconditionRequired);
        }

        if (!EntityTag.TryParse(ifMatch, out var expected) || expected != calendar.Version)
        {
            LogConflict(logger, key);
            return (null, SlaError.PreconditionFailed);
        }

        // Loaded at the If-Match version, so the UPDATE/DELETE's "WHERE xmin = ..." catches a concurrent write.
        return (calendar, null);
    }

    private async Task<SlaError?> SaveAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            LogConflict(logger, key);
            return SlaError.PreconditionFailed;
        }
    }

    internal static (string Field, string Message)? ValidateKey(string? key) =>
        key is not null && KeyPattern().IsMatch(key) ? null : ("key", "Keys must be 2-63 characters: lowercase letters, digits and underscores, starting with a letter.");

    private static SlaError Duplicate(string key) => SlaError.Conflict("key", $"A calendar with key '{key}' already exists.");

    private static SlaError InUse(string key) => SlaError.Conflict("key", $"Calendar '{key}' is used by SLA policies or timers, so it can't be deleted.");

    [GeneratedRegex("^[a-z][a-z0-9_]{1,62}$")]
    internal static partial Regex KeyPattern();

    [LoggerMessage(EventId = 9000, Level = LogLevel.Information, Message = "Created SLA calendar {CalendarKey} in {TimeZone} (24x7: {AlwaysOpen})")]
    private static partial void LogCreated(ILogger logger, string calendarKey, string timeZone, bool alwaysOpen);

    [LoggerMessage(EventId = 9001, Level = LogLevel.Information, Message = "Updated SLA calendar {CalendarKey} in {TimeZone} (24x7: {AlwaysOpen})")]
    private static partial void LogUpdated(ILogger logger, string calendarKey, string timeZone, bool alwaysOpen);

    [LoggerMessage(EventId = 9002, Level = LogLevel.Information, Message = "Deleted SLA calendar {CalendarKey}")]
    private static partial void LogDeleted(ILogger logger, string calendarKey);

    [LoggerMessage(EventId = 9003, Level = LogLevel.Information, Message = "Concurrency conflict on SLA calendar {CalendarKey}")]
    private static partial void LogConflict(ILogger logger, string calendarKey);
}
