using System.Text.Json.Serialization;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Host.ReportFiles;

/// <summary>
/// Saved reports and dashboards as a file. It holds no ids, owners or figures; groups and people in conditions are named
/// by key and email address where possible.
/// </summary>
public sealed record ReportFile(int FormatVersion, IReadOnlyList<ReportFileReport>? Reports, IReadOnlyList<ReportFileDashboard>? Dashboards)
{
    public const int CurrentFormatVersion = 1;
}

/// <param name="Key">Names the report within this file, for the dashboards that show it.</param>
/// <param name="Sharing">Left out, it's private.</param>
public sealed record ReportFileReport(string Key, string Name, string? Description, ReportDefinition? Definition, ReportSharingDto? Sharing);

/// <param name="Key">Names the dashboard within this file.</param>
/// <param name="Sharing">Left out, it's private.</param>
/// <param name="MissingReports">How many of its reports aren't in the file.</param>
public sealed record ReportFileDashboard(
    string Key, string Name, string? Description, IReadOnlyList<ReportFileTile>? Tiles, ReportSharingDto? Sharing, int MissingReports = 0);

/// <param name="Report">The key of a report in the file.</param>
public sealed record ReportFileTile(string Report, bool IsWide);

/// <summary>How widely something has to be shared to be exported.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReportExportLevel>))]
public enum ReportExportLevel
{
    /// <summary>Only what's shared with everyone who can see reports.</summary>
    Everyone,

    /// <summary>Also what's shared with some roles.</summary>
    Roles,

    /// <summary>Everything you can see, including your own private ones.</summary>
    All,
}

[JsonConverter(typeof(JsonStringEnumConverter<ReportImportSharing>))]
public enum ReportImportSharing
{
    /// <summary>Only the person importing sees them.</summary>
    Private,

    /// <summary>As the file says, with the roles that exist here.</summary>
    AsFile,
}

/// <param name="Kind"><c>report</c> or <c>dashboard</c>.</param>
/// <param name="Key">Its key in the file.</param>
/// <param name="Sharing">Who would see it here.</param>
public sealed record ReportImportItem(string Kind, string Key, string Name, PackageOutcome Outcome, ReportSharingDto Sharing, IReadOnlyList<string> Messages);

/// <param name="Applied">False for a dry run, and when anything was refused: then nothing was imported.</param>
public sealed record ReportImportResult(bool Applied, bool DryRun, IReadOnlyList<ReportImportItem> Items);
