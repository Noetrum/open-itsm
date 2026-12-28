using Microsoft.Extensions.Options;
using Noetrum.Modules.Settings.Contracts;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>Service desk limits administrators can change while the app runs.</summary>
internal static class ServiceDeskSettings
{
    public const string MaxExportRows = "workitems.max_export_rows";

    /// <summary>An export is built in memory, so the highest limit keeps one export from exhausting the server.</summary>
    public static SystemSettingDefinition ExportRows { get; } = new(
        MaxExportRows,
        "Work items per CSV export",
        "The most work items one CSV export can hold. Larger exports are refused, never cut short. High limits use more server memory.",
        Minimum: 1,
        Maximum: 25_000,
        Default: () => 5_000);

    public const string MaxCommandItems = "workitems.max_command_items";

    /// <summary>Each item is a full edit with its own checks inside one request, so the highest limit keeps a run from timing out.</summary>
    public static SystemSettingDefinition CommandItems { get; } = new(
        MaxCommandItems,
        "Work items per bulk command",
        "The most work items one bulk command can change at a time. High limits make a run take longer.",
        Minimum: 1,
        Maximum: 500,
        Default: () => 200);

    public const string MaxAlertIncidentsPerHour = "alerts.max_incidents_per_hour";

    public static SystemSettingDefinition AlertIncidentsPerHour(IOptionsMonitor<AlertOptions> options) => new(
        MaxAlertIncidentsPerHour,
        "Incidents per alert per hour",
        "How many incidents one monitoring alert can open in an hour. Past that, a flapping alert adds notes to its latest incident. 0 turns the limit off.",
        Minimum: 0,
        Maximum: AlertOptions.HighestMaxIncidentsPerHour,
        Default: () => options.CurrentValue.MaxIncidentsPerHour);
}
