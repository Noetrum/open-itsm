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
    public const string Computer = "computer";
    public const string Server = "server";
    public const string Application = "application";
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
        new(Computer, "Computer", BaseFamily.ConfigurationItem, ConfigurationItem, IsAbstract: false),
        new(Server, "Server", BaseFamily.ConfigurationItem, Computer, IsAbstract: false),
        new(Application, "Application", BaseFamily.ConfigurationItem, ConfigurationItem, IsAbstract: false),
        new(Record, "Record", BaseFamily.Record, null, IsAbstract: true),
    ];

    private static readonly FrozenDictionary<string, CoreType> ByKey = All.ToFrozenDictionary(t => t.Key, StringComparer.Ordinal);

    public static bool TryGet(string key, out CoreType type) => ByKey.TryGetValue(key, out type!);
}
