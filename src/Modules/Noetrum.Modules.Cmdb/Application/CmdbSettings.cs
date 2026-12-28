using Microsoft.Extensions.Options;
using Noetrum.Modules.Settings.Contracts;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>CMDB limits administrators can change while the app runs.</summary>
internal static class CmdbSettings
{
    public const string MaxLinksPerWorkItem = "cmdb.max_links_per_work_item";

    public static SystemSettingDefinition LinksPerWorkItem(IOptionsMonitor<CmdbOptions> options) => new(
        MaxLinksPerWorkItem,
        "Configuration items per ticket",
        "How many configuration items one ticket can be linked to. Lowering it keeps links that already exist.",
        Minimum: 1,
        Maximum: CmdbOptions.HighestMaxLinksPerWorkItem,
        Default: () => options.CurrentValue.MaxLinksPerWorkItem);
}
