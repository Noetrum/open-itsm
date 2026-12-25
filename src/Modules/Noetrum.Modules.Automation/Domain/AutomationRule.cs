using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Automation.Domain;

/// <summary>
/// After-save automation: when a work item event fires for a type (or a type derived from it) and the condition
/// holds, the actions run, in order, as the automation rule.
/// </summary>
[Audited("automation.rule")]
public sealed class AutomationRule
{
    public AutomationRule(Guid id, string key, string name, string typeKey)
    {
        Id = id;
        Key = key;
        Name = name;
        TypeKey = typeKey;
    }

    public Guid Id { get; private init; }

    public string Key { get; private init; }

    public string Name { get; set; }

    public string? Description { get; set; }

    public bool IsEnabled { get; set; } = true;

    /// <summary>The rule applies to records of this type and of every type derived from it.</summary>
    public string TypeKey { get; set; }

    /// <summary>Event types that trigger the rule, e.g. <c>workitem.created</c>.</summary>
    public List<string> Triggers { get; set; } = [];

    /// <summary>JSON Logic over the record, with the event under <c>event</c>. <c>null</c> means always.</summary>
    public JsonObject? Condition { get; set; }

    /// <summary>The actions, as a JSON array of <c>AutomationActionDto</c>.</summary>
    public JsonNode Actions { get; set; } = new JsonArray();

    /// <summary>Rules for the same event run in ascending order, then by key.</summary>
    public int Order { get; set; }

    [AuditIgnore]
    public uint Version { get; private set; }
}
