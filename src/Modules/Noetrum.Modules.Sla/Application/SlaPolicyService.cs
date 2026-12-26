using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.Sla.Data;
using Noetrum.Modules.Sla.Domain;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.Sla.Application;

/// <summary>Manages SLA policies. Changes apply to items created afterwards; running timers keep their targets.</summary>
public sealed partial class SlaPolicyService(
    SlaDbContext db,
    ITypeSchemaService schemas,
    JsonLogicEvaluator evaluator,
    TimeProvider timeProvider,
    ILogger<SlaPolicyService> logger)
{
    /// <summary>A year of business minutes is far beyond any sensible target.</summary>
    public const int MaxTargetMinutes = 366 * 24 * 60;

    public async Task<IReadOnlyList<SlaPolicyDto>> ListAsync(CancellationToken cancellationToken)
    {
        var policies = await db.Policies.AsNoTracking().OrderBy(p => p.Order).ThenBy(p => p.Key).ToListAsync(cancellationToken);
        var calendars = await db.Calendars.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Key, cancellationToken);
        return [.. policies.Select(p => ToDto(p, calendars.GetValueOrDefault(p.CalendarId, string.Empty)))];
    }

    public async Task<VersionedSlaPolicy?> GetAsync(string key, CancellationToken cancellationToken)
    {
        var found = await db.Policies.AsNoTracking()
            .Where(p => p.Key == key)
            .Join(db.Calendars.AsNoTracking(), p => p.CalendarId, c => c.Id, (p, c) => new { Policy = p, CalendarKey = c.Key })
            .SingleOrDefaultAsync(cancellationToken);
        return found is null ? null : new VersionedSlaPolicy(ToDto(found.Policy, found.CalendarKey), found.Policy.Version);
    }

    public async Task<SlaResult<VersionedSlaPolicy>> CreateAsync(CreateSlaPolicyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var spec = Spec.From(request);
        if (SlaError.FromChecks([SlaCalendarService.ValidateKey(request.Key)]) is { } badKey)
        {
            return badKey;
        }

        var (calendarId, invalid) = await ValidateAsync(spec, cancellationToken);
        if (calendarId is not { } calendar)
        {
            return invalid ?? SlaError.Invalid("calendarKey", "Choose a calendar.");
        }

        if (await db.Policies.AnyAsync(p => p.Key == request.Key, cancellationToken))
        {
            return Duplicate(request.Key);
        }

        var policy = new SlaPolicy(OrderedIds.Next(timeProvider.GetUtcNow()), request.Key, spec.Name.Trim(), spec.TypeKey, calendar);
        spec.ApplyTo(policy, calendar);
        db.Policies.Add(policy);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Duplicate(request.Key);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return SlaError.Invalid("calendarKey", $"Calendar '{spec.CalendarKey}' does not exist.");
        }

        LogCreated(logger, policy.Key, policy.TypeKey, spec.CalendarKey, policy.IsEnabled);
        return new VersionedSlaPolicy(ToDto(policy, spec.CalendarKey), policy.Version);
    }

    public async Task<SlaResult<VersionedSlaPolicy>> UpdateAsync(string key, UpdateSlaPolicyRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (policy, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (policy is null)
        {
            return error ?? SlaError.NotFound(key);
        }

        var spec = Spec.From(request);
        var (calendarId, invalid) = await ValidateAsync(spec, cancellationToken);
        if (calendarId is not { } calendar)
        {
            return invalid ?? SlaError.Invalid("calendarKey", "Choose a calendar.");
        }

        spec.ApplyTo(policy, calendar);
        try
        {
            if (await SaveAsync(key, cancellationToken) is { } conflict)
            {
                return conflict;
            }
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return SlaError.Invalid("calendarKey", $"Calendar '{spec.CalendarKey}' does not exist.");
        }

        LogUpdated(logger, key, policy.TypeKey, spec.CalendarKey, policy.IsEnabled);
        return new VersionedSlaPolicy(ToDto(policy, spec.CalendarKey), policy.Version);
    }

    /// <summary>Deletes a policy. Items it already applies to keep their timers.</summary>
    public async Task<SlaResult<bool>> DeleteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        var (policy, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (policy is null)
        {
            return error ?? SlaError.NotFound(key);
        }

        db.Policies.Remove(policy);
        if (await SaveAsync(key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogDeleted(logger, key);
        return true;
    }

    /// <summary>Validates the definition; returns the calendar's id when it's valid.</summary>
    private async Task<(Guid? CalendarId, SlaError? Error)> ValidateAsync(Spec spec, CancellationToken cancellationToken)
    {
        var checks = new List<(string Field, string Message)?>
        {
            string.IsNullOrWhiteSpace(spec.Name) ? ("name", "Name is required.") : spec.Name.Length > 100 ? ("name", "Name must be at most 100 characters.") : null,
            spec.Description?.Length > 1000 ? ("description", "Description must be at most 1000 characters.") : null,
            spec.ResponseMinutes is null && spec.ResolutionMinutes is null ? ("resolutionMinutes", "Set a response target, a resolution target or both.") : null,
            spec.ResponseMinutes is { } response && (response < 1 || response > MaxTargetMinutes) ? ("responseMinutes", $"Targets are between 1 and {MaxTargetMinutes} business minutes.") : null,
            spec.ResolutionMinutes is { } resolution && (resolution < 1 || resolution > MaxTargetMinutes) ? ("resolutionMinutes", $"Targets are between 1 and {MaxTargetMinutes} business minutes.") : null,
        };
        if (spec.Condition is not null && evaluator.FindUnknownOperators(spec.Condition) is { Count: > 0 } unknown)
        {
            checks.Add(("condition", $"Unknown operators: {string.Join(", ", unknown)}."));
        }

        var type = string.IsNullOrWhiteSpace(spec.TypeKey) ? null : await schemas.GetTypeAsync(spec.TypeKey, cancellationToken);
        if (type is null || type.Family != BaseFamily.WorkItem)
        {
            checks.Add(("typeKey", $"'{spec.TypeKey}' is not a work item type."));
        }

        var calendarKey = spec.CalendarKey;
        var calendarId = await db.Calendars.AsNoTracking().Where(c => c.Key == calendarKey).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(cancellationToken);
        if (calendarId is null)
        {
            checks.Add(("calendarKey", $"Calendar '{spec.CalendarKey}' does not exist."));
        }

        return SlaError.FromChecks(checks) is { } invalid ? (null, invalid) : (calendarId, null);
    }

    private async Task<(SlaPolicy? Policy, SlaError? Error)> FindForWriteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        var policy = await db.Policies.SingleOrDefaultAsync(p => p.Key == key, cancellationToken);
        if (policy is null)
        {
            return (null, SlaError.NotFound($"SLA policy '{key}' does not exist."));
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return (null, SlaError.PreconditionRequired);
        }

        if (!EntityTag.TryParse(ifMatch, out var expected) || expected != policy.Version)
        {
            LogConflict(logger, key);
            return (null, SlaError.PreconditionFailed);
        }

        return (policy, null);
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

    private static SlaError Duplicate(string key) => SlaError.Conflict("key", $"An SLA policy with key '{key}' already exists.");

    private static SlaPolicyDto ToDto(SlaPolicy p, string calendarKey) =>
        new(p.Key, p.Name, p.Description, p.IsEnabled, p.TypeKey, (JsonObject?)p.Condition?.DeepClone(), p.Order, p.ResponseMinutes, p.ResolutionMinutes, calendarKey);

    /// <summary>The definition shared by create and update requests.</summary>
    private sealed record Spec(
        string Name, string? Description, bool IsEnabled, string TypeKey, JsonObject? Condition, int Order, int? ResponseMinutes, int? ResolutionMinutes, string CalendarKey)
    {
        public static Spec From(CreateSlaPolicyRequest r) =>
            new(r.Name ?? string.Empty, NullIfBlank(r.Description), r.IsEnabled, r.TypeKey ?? string.Empty, r.Condition, r.Order, r.ResponseMinutes, r.ResolutionMinutes, r.CalendarKey ?? string.Empty);

        public static Spec From(UpdateSlaPolicyRequest r) =>
            new(r.Name ?? string.Empty, NullIfBlank(r.Description), r.IsEnabled, r.TypeKey ?? string.Empty, r.Condition, r.Order, r.ResponseMinutes, r.ResolutionMinutes, r.CalendarKey ?? string.Empty);

        public void ApplyTo(SlaPolicy policy, Guid calendarId)
        {
            policy.Name = Name.Trim();
            policy.Description = Description;
            policy.IsEnabled = IsEnabled;
            policy.TypeKey = TypeKey;
            policy.Condition = (JsonObject?)Condition?.DeepClone();
            policy.Order = Order;
            policy.ResponseMinutes = ResponseMinutes;
            policy.ResolutionMinutes = ResolutionMinutes;
            policy.CalendarId = calendarId;
        }

        private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    [LoggerMessage(EventId = 9010, Level = LogLevel.Information, Message = "Created SLA policy {PolicyKey} for type {TypeKey} on calendar {CalendarKey} (enabled: {Enabled})")]
    private static partial void LogCreated(ILogger logger, string policyKey, string typeKey, string? calendarKey, bool enabled);

    [LoggerMessage(EventId = 9011, Level = LogLevel.Information, Message = "Updated SLA policy {PolicyKey} for type {TypeKey} on calendar {CalendarKey} (enabled: {Enabled})")]
    private static partial void LogUpdated(ILogger logger, string policyKey, string typeKey, string? calendarKey, bool enabled);

    [LoggerMessage(EventId = 9012, Level = LogLevel.Information, Message = "Deleted SLA policy {PolicyKey}")]
    private static partial void LogDeleted(ILogger logger, string policyKey);

    [LoggerMessage(EventId = 9013, Level = LogLevel.Information, Message = "Concurrency conflict on SLA policy {PolicyKey}")]
    private static partial void LogConflict(ILogger logger, string policyKey);
}
