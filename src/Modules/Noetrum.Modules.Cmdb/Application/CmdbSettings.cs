using Microsoft.Extensions.Options;
using Noetrum.Modules.Settings.Contracts;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>CMDB limits administrators can change while the app runs.</summary>
internal static class CmdbSettings
{
    public const string MaxLinksPerWorkItem = "cmdb.max_links_per_work_item";

    public const string ExpiryReminderDays = "cmdb.expiry_reminder_days";

    public static SystemSettingDefinition ExpiryReminders { get; } = new(
        ExpiryReminderDays,
        "Days before expiry to send a reminder",
        "How long before a certificate, warranty or support contract ends its technical owner, or else its support group, is first reminded. They're reminded again a week before and once it has passed. 0 turns reminders off.",
        Minimum: 0,
        Maximum: 365,
        Default: () => CiExpiry.DefaultPeriodDays);

    public const string MaxRelationshipsPerItem = "cmdb.max_relationships_per_item";

    public static SystemSettingDefinition RelationshipsPerItem(IOptionsMonitor<CmdbOptions> options) => new(
        MaxRelationshipsPerItem,
        "Relationships per configuration item",
        "How many relationships one configuration item can have, in both directions together. Lowering it keeps relationships that already exist.",
        Minimum: 1,
        Maximum: CmdbOptions.HighestMaxRelationshipsPerItem,
        Default: () => options.CurrentValue.MaxRelationshipsPerItem);

    public const string MaxCommandItems = "cmdb.max_command_items";

    /// <summary>Each item is a full edit with its own checks inside one request, so the highest limit keeps a run from timing out.</summary>
    public static SystemSettingDefinition CommandItems { get; } = new(
        MaxCommandItems,
        "Configuration items per bulk command",
        "The most configuration items one bulk command can change at a time. High limits make a run take longer.",
        Minimum: 1,
        Maximum: 500,
        Default: () => 200);

    public static SystemSettingDefinition LinksPerWorkItem(IOptionsMonitor<CmdbOptions> options) => new(
        MaxLinksPerWorkItem,
        "Configuration items per ticket",
        "How many configuration items one ticket can be linked to. Lowering it keeps links that already exist.",
        Minimum: 1,
        Maximum: CmdbOptions.HighestMaxLinksPerWorkItem,
        Default: () => options.CurrentValue.MaxLinksPerWorkItem);
}
