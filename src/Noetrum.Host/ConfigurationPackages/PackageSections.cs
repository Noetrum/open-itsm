using Noetrum.Authorization;

namespace Noetrum.Host.ConfigurationPackages;

/// <summary>The sections of a package, by their JSON names, and the permission each needs.</summary>
internal static class PackageSections
{
    public const string ValueLists = "valueLists";
    public const string Types = "types";
    public const string SlaCalendars = "slaCalendars";
    public const string SlaPolicies = "slaPolicies";
    public const string ApprovalPolicies = "approvalPolicies";
    public const string CatalogItems = "catalogItems";
    public const string Commands = "commands";
    public const string AutomationRules = "automationRules";
    public const string CmdbCommands = "cmdbCommands";

    /// <summary>Section to permission, the same one its own endpoints need.</summary>
    public static readonly IReadOnlyDictionary<string, string> Permissions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ValueLists] = CorePermissions.MetadataManage,
        [Types] = CorePermissions.MetadataManage,
        [SlaCalendars] = CorePermissions.SlaManage,
        [SlaPolicies] = CorePermissions.SlaManage,
        [ApprovalPolicies] = CorePermissions.ApprovalsManage,
        [CatalogItems] = CorePermissions.CatalogManage,
        [Commands] = CorePermissions.MetadataManage,
        [AutomationRules] = CorePermissions.AutomationManage,
        [CmdbCommands] = CorePermissions.MetadataManage,
    };

    /// <summary>The sections with something in them, which are the ones importing needs permission for.</summary>
    public static IEnumerable<string> In(ConfigurationPackage package)
    {
        var counts = new (string Section, int? Count)[]
        {
            (ValueLists, package.ValueLists?.Count),
            (Types, package.Types?.Count),
            (SlaCalendars, package.SlaCalendars?.Count),
            (SlaPolicies, package.SlaPolicies?.Count),
            (ApprovalPolicies, package.ApprovalPolicies?.Count),
            (CatalogItems, package.CatalogItems?.Count),
            (Commands, package.Commands?.Count),
            (AutomationRules, package.AutomationRules?.Count),
            (CmdbCommands, package.CmdbCommands?.Count),
        };
        return counts.Where(c => c.Count > 0).Select(c => c.Section);
    }
}
