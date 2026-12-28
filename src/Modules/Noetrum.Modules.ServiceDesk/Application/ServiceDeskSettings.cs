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
}
