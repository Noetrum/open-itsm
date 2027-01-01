using Microsoft.Extensions.Options;
using Noetrum.Modules.Settings.Contracts;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>Service desk settings administrators can change while the app runs.</summary>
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

    public const string MaxAttachmentMegabytes = "attachments.max_megabytes";

    /// <summary>A file is held in memory while it's saved or sent, and the server refuses requests of 30 MB, so the limit stays below that.</summary>
    public static SystemSettingDefinition AttachmentMegabytes { get; } = new(
        MaxAttachmentMegabytes,
        "Megabytes per attachment",
        "The largest file people can attach to a work item, in MB. Files are kept in the database, so high limits make it and its backups grow faster.",
        Minimum: 1,
        Maximum: 25,
        Default: () => 10);

    public const string MaxAttachmentsPerItem = "attachments.max_per_item";

    public static SystemSettingDefinition AttachmentsPerItem { get; } = new(
        MaxAttachmentsPerItem,
        "Attachments per work item",
        "The most files one work item can have. 0 turns adding files off; those already there stay available.",
        Minimum: 0,
        Maximum: 200,
        Default: () => 20);

    public const string WatchersWithoutAccess = "watchers.allow_without_access";

    /// <summary>Off unless an administrator decides otherwise, since it sends ticket content to people who can't open the ticket.</summary>
    public static SystemSettingDefinition AllowWatchersWithoutAccess { get; } = new(
        WatchersWithoutAccess,
        "Watchers who can't open the ticket",
        "Lets staff who choose a ticket's watchers add people who can't open it, such as a requester's colleague. Those people are sent its title, status changes and public notes, never internal ones, and still can't open it. Turning this off stops that at once.",
        Minimum: 0,
        Maximum: 1,
        Default: () => 0,
        IsSwitch: true);

    public const string SurveyDays = "surveys.days_to_answer";

    public static SystemSettingDefinition DaysToAnswerSurveys { get; } = new(
        SurveyDays,
        "Days to rate a resolved ticket",
        "How long requesters can rate how their incident or request was handled, counted from when it was resolved. They're asked in the message that it was resolved. 0 turns ratings off; those already given stay.",
        Minimum: 0,
        Maximum: 90,
        Default: () => 14);

    public const string MaxAlertIncidentsPerHour = "alerts.max_incidents_per_hour";

    public static SystemSettingDefinition AlertIncidentsPerHour(IOptionsMonitor<AlertOptions> options) => new(
        MaxAlertIncidentsPerHour,
        "Incidents per alert per hour",
        "How many incidents one monitoring alert can open in an hour. Past that, a flapping alert adds notes to its latest incident. 0 turns the limit off.",
        Minimum: 0,
        Maximum: AlertOptions.HighestMaxIncidentsPerHour,
        Default: () => options.CurrentValue.MaxIncidentsPerHour);
}
