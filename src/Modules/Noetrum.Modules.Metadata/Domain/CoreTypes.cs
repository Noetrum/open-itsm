using System.Collections.Frozen;

namespace Noetrum.Modules.Metadata.Domain;

/// <summary>A type shipped in code. Admins can add fields and rules to core types and derive from them.</summary>
public sealed record CoreType(string Key, string Name, BaseFamily Family, string? ParentKey, bool IsAbstract);

public static class CoreTypes
{
    public const string WorkItem = "work_item";
    public const string Incident = "incident";
    public const string ServiceRequest = "service_request";
    public const string Problem = "problem";
    public const string Change = "change";
    public const string Task = "task";
    public const string ConfigurationItem = "configuration_item";
    public const string Hardware = "hardware";
    public const string Computer = "computer";
    public const string NetworkDevice = "network_device";
    public const string BusinessService = "business_service";
    public const string Database = "database";
    public const string Server = "server";
    public const string Application = "application";
    public const string HypervisorHost = "hypervisor_host";
    public const string MobileDevice = "mobile_device";
    public const string CloudResource = "cloud_resource";
    public const string Certificate = "certificate";
    public const string Record = "record";

    public static IReadOnlyList<CoreType> All { get; } =
    [
        new(WorkItem, "Work Item", BaseFamily.WorkItem, null, IsAbstract: true),
        new(Incident, "Incident", BaseFamily.WorkItem, WorkItem, IsAbstract: false),
        new(ServiceRequest, "Service Request", BaseFamily.WorkItem, WorkItem, IsAbstract: false),
        new(Problem, "Problem", BaseFamily.WorkItem, WorkItem, IsAbstract: false),
        new(Change, "Change", BaseFamily.WorkItem, WorkItem, IsAbstract: false),
        new(Task, "Task", BaseFamily.WorkItem, WorkItem, IsAbstract: false),
        new(ConfigurationItem, "Configuration Item", BaseFamily.ConfigurationItem, null, IsAbstract: true),
        // Physical or virtual equipment: what serial numbers, asset tags and network addresses belong to.
        new(Hardware, "Hardware", BaseFamily.ConfigurationItem, ConfigurationItem, IsAbstract: true),
        new(Computer, "Computer", BaseFamily.ConfigurationItem, Hardware, IsAbstract: false),
        new(Server, "Server", BaseFamily.ConfigurationItem, Computer, IsAbstract: false),
        new(HypervisorHost, "Hypervisor Host", BaseFamily.ConfigurationItem, Server, IsAbstract: false),
        // A computer, so phones and tablets have a user and an operating system too.
        new(MobileDevice, "Mobile Device", BaseFamily.ConfigurationItem, Computer, IsAbstract: false),
        new(NetworkDevice, "Network Device", BaseFamily.ConfigurationItem, Hardware, IsAbstract: false),
        new(Application, "Application", BaseFamily.ConfigurationItem, ConfigurationItem, IsAbstract: false),
        new(Database, "Database", BaseFamily.ConfigurationItem, Application, IsAbstract: false),
        new(CloudResource, "Cloud Resource", BaseFamily.ConfigurationItem, ConfigurationItem, IsAbstract: false),
        new(Certificate, "Certificate", BaseFamily.ConfigurationItem, ConfigurationItem, IsAbstract: false),
        // A service as the business sees it (email, payroll), which the other items support (ITIL service-based CMDB).
        new(BusinessService, "Business Service", BaseFamily.ConfigurationItem, ConfigurationItem, IsAbstract: false),
        new(Record, "Record", BaseFamily.Record, null, IsAbstract: true),
    ];

    /// <summary>
    /// Core types added since administrators could define types, so one of theirs may already have the key. Theirs then
    /// replaces the core type, which is why nothing in <see cref="All"/> may derive from these.
    /// </summary>
    public static IReadOnlySet<string> AddedLater { get; } = new HashSet<string>(StringComparer.Ordinal) { HypervisorHost, MobileDevice, CloudResource, Certificate };

    private static readonly FrozenDictionary<string, CoreType> ByKey = All.ToFrozenDictionary(t => t.Key, StringComparer.Ordinal);

    public static bool TryGet(string key, out CoreType type) => ByKey.TryGetValue(key, out type!);
}
