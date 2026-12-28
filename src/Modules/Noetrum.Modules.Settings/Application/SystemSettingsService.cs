using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Settings.Contracts;
using Noetrum.Modules.Settings.Data;
using Noetrum.Modules.Settings.Domain;
using Noetrum.SharedKernel.Concurrency;
using Npgsql;

namespace Noetrum.Modules.Settings.Application;

/// <summary>Lists, changes and resets settings. Endpoints require <c>system.manage</c>; changes are audited.</summary>
public sealed partial class SystemSettingsService(SettingsDbContext db, SystemSettingCatalog catalog, ILogger<SystemSettingsService> logger)
{
    /// <summary>The version of a setting nobody saved a value for. Postgres never gives a row this one.</summary>
    private const uint NotSaved = 0;

    public async Task<IReadOnlyList<SystemSettingDto>> ListAsync(CancellationToken cancellationToken)
    {
        var saved = await db.Settings.AsNoTracking().ToDictionaryAsync(s => s.Key, StringComparer.Ordinal, cancellationToken);
        return [.. catalog.All.Select(d => ToDto(d, saved.GetValueOrDefault(d.Key)))];
    }

    public async Task<SystemSettingDto?> GetAsync(string key, CancellationToken cancellationToken) =>
        catalog.Find(key) is { } definition
            ? ToDto(definition, await db.Settings.AsNoTracking().SingleOrDefaultAsync(s => s.Key == key, cancellationToken))
            : null;

    public async Task<SettingsResult> UpdateAsync(string key, UpdateSystemSettingRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (catalog.Find(key) is not { } definition)
        {
            return SettingsError.NotFound(key);
        }

        var setting = await db.Settings.SingleOrDefaultAsync(s => s.Key == key, cancellationToken);
        if (CheckVersion(key, setting, ifMatch) is { } stale)
        {
            return stale;
        }

        if (request.Value < definition.Minimum || request.Value > definition.Maximum)
        {
            return new SettingsError(SettingsErrorKind.Validation, $"Enter a whole number from {definition.Minimum} to {definition.Maximum}.");
        }

        var before = SystemSettingCatalog.Effective(definition, setting?.Value);
        if (setting is null)
        {
            setting = new SystemSetting(key, request.Value);
            db.Settings.Add(setting);
        }
        else
        {
            setting.Value = request.Value;
        }

        if (await SaveAsync(key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogChanged(logger, key, before, setting.Value);
        return ToDto(definition, setting);
    }

    /// <summary>Removes the saved value, so the default applies again. Resetting a setting that has none changes nothing.</summary>
    public async Task<SettingsResult> ResetAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        if (catalog.Find(key) is not { } definition)
        {
            return SettingsError.NotFound(key);
        }

        var setting = await db.Settings.SingleOrDefaultAsync(s => s.Key == key, cancellationToken);
        if (CheckVersion(key, setting, ifMatch) is { } stale)
        {
            return stale;
        }

        var reset = ToDto(definition, null);
        if (setting is not null)
        {
            db.Settings.Remove(setting);
            if (await SaveAsync(key, cancellationToken) is { } conflict)
            {
                return conflict;
            }

            LogReset(logger, key, setting.Value, reset.Value);
        }

        return reset;
    }

    private SettingsError? CheckVersion(string key, SystemSetting? setting, string? ifMatch)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return SettingsError.PreconditionRequired;
        }

        if (EntityTag.TryParse(ifMatch, out var expected) && expected == (setting?.Version ?? NotSaved))
        {
            return null;
        }

        LogConflict(logger, key);
        return SettingsError.PreconditionFailed;
    }

    private async Task<SettingsError?> SaveAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            LogConflict(logger, key);
            return SettingsError.PreconditionFailed;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Someone else saved the setting's first value at the same time.
            LogConflict(logger, key);
            return SettingsError.PreconditionFailed;
        }
    }

    private static SystemSettingDto ToDto(SystemSettingDefinition definition, SystemSetting? saved) => new(
        definition.Key,
        definition.Name,
        definition.Description,
        SystemSettingCatalog.Effective(definition, saved?.Value),
        definition.Default(),
        definition.Minimum,
        definition.Maximum,
        saved is not null,
        EntityTag.Format(saved?.Version ?? NotSaved));

    [LoggerMessage(Level = LogLevel.Information, Message = "Setting {SettingKey} changed from {OldValue} to {NewValue}")]
    private static partial void LogChanged(ILogger logger, string settingKey, int oldValue, int newValue);

    [LoggerMessage(Level = LogLevel.Information, Message = "Setting {SettingKey} reset from {OldValue} to its default {DefaultValue}")]
    private static partial void LogReset(ILogger logger, string settingKey, int oldValue, int defaultValue);

    [LoggerMessage(Level = LogLevel.Information, Message = "Change to setting {SettingKey} refused: it changed since it was read")]
    private static partial void LogConflict(ILogger logger, string settingKey);
}
