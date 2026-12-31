using System.Text.Json.Nodes;
using Noetrum.Modules.Sla.Domain;

namespace Noetrum.Modules.Sla.Application;

/// <summary>Working hours on one weekday, as local times in the calendar's zone.</summary>
/// <param name="Start"><c>HH:mm</c>, from <c>00:00</c> to <c>23:59</c>.</param>
/// <param name="End"><c>HH:mm</c> after <paramref name="Start"/>; <c>24:00</c> is the end of the day. Overnight hours are two intervals.</param>
public sealed record WorkingHoursDto(DayOfWeek Day, string Start, string End);

/// <summary>A whole local day on which the calendar is closed.</summary>
public sealed record HolidayDto(DateOnly Date, string? Name = null);

/// <param name="TimeZone">IANA time zone id, e.g. <c>Europe/London</c> or <c>UTC</c>.</param>
/// <param name="AlwaysOpen">24x7: every minute counts. Leave hours and holidays empty.</param>
/// <param name="Hours">Working intervals; at least one unless always open. Intervals on the same day can't overlap.</param>
/// <param name="Holidays">Closed days; each date once.</param>
public sealed record CreateSlaCalendarRequest(
    string Key,
    string Name,
    string TimeZone,
    bool AlwaysOpen = false,
    IReadOnlyList<WorkingHoursDto>? Hours = null,
    IReadOnlyList<HolidayDto>? Holidays = null,
    string? Description = null);

/// <summary>Replaces a calendar's definition; its key can't change.</summary>
public sealed record UpdateSlaCalendarRequest(
    string Name,
    string TimeZone,
    bool AlwaysOpen = false,
    IReadOnlyList<WorkingHoursDto>? Hours = null,
    IReadOnlyList<HolidayDto>? Holidays = null,
    string? Description = null);

public sealed record SlaCalendarDto(
    string Key,
    string Name,
    string? Description,
    string TimeZone,
    bool AlwaysOpen,
    IReadOnlyList<WorkingHoursDto> Hours,
    IReadOnlyList<HolidayDto> Holidays);

public sealed record VersionedSlaCalendar(SlaCalendarDto Calendar, ulong Version);

/// <param name="TypeKey">The policy applies to this work item type and every type derived from it.</param>
/// <param name="CalendarKey">The business-hours calendar targets are measured on.</param>
/// <param name="ResponseMinutes">Business minutes to the first response; omit for no response target.</param>
/// <param name="ResolutionMinutes">Business minutes to resolution; omit for no resolution target. Set at least one target.</param>
/// <param name="Condition">JSON Logic over the item as it is when created (core fields at the root, extension fields under <c>ext</c>). Omit for always.</param>
/// <param name="Order">Policies are tried in ascending order, then by key; the first that applies wins.</param>
public sealed record CreateSlaPolicyRequest(
    string Key,
    string Name,
    string TypeKey,
    string CalendarKey,
    int? ResponseMinutes = null,
    int? ResolutionMinutes = null,
    JsonObject? Condition = null,
    string? Description = null,
    bool IsEnabled = true,
    int Order = 0);

/// <summary>Replaces a policy's definition; its key can't change. Items already created keep the targets they started with.</summary>
public sealed record UpdateSlaPolicyRequest(
    string Name,
    string TypeKey,
    string CalendarKey,
    int? ResponseMinutes = null,
    int? ResolutionMinutes = null,
    JsonObject? Condition = null,
    string? Description = null,
    bool IsEnabled = true,
    int Order = 0);

public sealed record SlaPolicyDto(
    string Key,
    string Name,
    string? Description,
    bool IsEnabled,
    string TypeKey,
    JsonObject? Condition,
    int Order,
    int? ResponseMinutes,
    int? ResolutionMinutes,
    string CalendarKey);

public sealed record VersionedSlaPolicy(SlaPolicyDto Policy, ulong Version);

/// <param name="PolicyKey">The policy chosen when the item was created; null when none applied (then there are no timers).</param>
public sealed record WorkItemSlaDto(Guid WorkItemId, string? PolicyKey, string? PolicyName, IReadOnlyList<SlaTimerDto> Timers);

/// <param name="TargetMinutes">Business minutes allowed.</param>
/// <param name="ElapsedMinutes">Business minutes used so far (whole minutes).</param>
/// <param name="RemainingMinutes">Target minus elapsed; negative when overdue.</param>
/// <param name="IsBreached">The target was passed before the timer was met (or is now, while it runs).</param>
/// <param name="DueAt">While running, when the target will be reached; for a breached timer, when it was. Null while paused or met in time.</param>
/// <param name="MetAt">When the response was given or the item (last) resolved.</param>
public sealed record SlaTimerDto(
    SlaTimerKind Kind,
    SlaTimerStatus Status,
    int TargetMinutes,
    int ElapsedMinutes,
    int RemainingMinutes,
    bool IsBreached,
    DateTimeOffset StartedAt,
    DateTimeOffset? DueAt,
    DateTimeOffset? MetAt,
    string CalendarKey,
    string CalendarName);

public enum SlaErrorKind
{
    Validation,
    NotFound,
    Conflict,
    PreconditionRequired,
    PreconditionFailed,
}

public sealed record SlaError(SlaErrorKind Kind, IReadOnlyDictionary<string, string[]> Errors)
{
    public static SlaError PreconditionRequired { get; } = new(SlaErrorKind.PreconditionRequired, new Dictionary<string, string[]> { [string.Empty] = ["Send the current ETag in If-Match."] });

    public static SlaError PreconditionFailed { get; } = new(SlaErrorKind.PreconditionFailed, new Dictionary<string, string[]> { [string.Empty] = ["It changed since you read it. Reload it and try again."] });

    public static SlaError Invalid(string field, string message) => new(SlaErrorKind.Validation, new Dictionary<string, string[]> { [field] = [message] });

    public static SlaError NotFound(string what) => new(SlaErrorKind.NotFound, new Dictionary<string, string[]> { [string.Empty] = [what] });

    public static SlaError Conflict(string field, string message) => new(SlaErrorKind.Conflict, new Dictionary<string, string[]> { [field] = [message] });

    /// <summary>A validation error for every failed check, or null when all passed.</summary>
    public static SlaError? FromChecks(IEnumerable<(string Field, string Message)?> checks)
    {
        var errors = checks
            .OfType<(string Field, string Message)>()
            .GroupBy(c => c.Field, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(c => c.Message).ToArray(), StringComparer.Ordinal);
        return errors.Count == 0 ? null : new SlaError(SlaErrorKind.Validation, errors);
    }
}

public sealed record SlaResult<T>(T? Value, SlaError? Error)
{
    public static implicit operator SlaResult<T>(SlaError error) => new(default, error);

    public static implicit operator SlaResult<T>(T value) => new(value, null);
}
