using System.Text.Json.Nodes;
using Noetrum.Modules.Metadata.Domain;

namespace Noetrum.Modules.Metadata.Tests;

/// <summary>Builders for admin-defined metadata used across tests.</summary>
internal static class Definitions
{
    public static TypeDefinition Type(string key, string parent, BaseFamily family = BaseFamily.WorkItem, bool isAbstract = false) =>
        new(Guid.NewGuid(), key, key, null, parent, family, isAbstract);

    public static FieldDefinition Field(string typeKey, string key, FieldType type = FieldType.Text, Action<FieldDefinition>? configure = null)
    {
        var field = new FieldDefinition(Guid.NewGuid(), typeKey, key, key, type);
        configure?.Invoke(field);
        return field;
    }

    public static RuleDefinition Rule(string typeKey, string ruleKey, string condition, string message = "rule failed", Action<RuleDefinition>? configure = null)
    {
        var rule = new RuleDefinition(Guid.NewGuid(), typeKey, ruleKey, RuleKind.Validation)
        {
            Condition = JsonNode.Parse(condition)!.AsObject(),
            Message = message,
        };
        configure?.Invoke(rule);
        return rule;
    }

    /// <summary>A rule of any kind; <paramref name="condition"/> <c>null</c> means "always".</summary>
    public static RuleDefinition Rule(string typeKey, string ruleKey, RuleKind kind, string? fieldKey = null, string? condition = null, Action<RuleDefinition>? configure = null)
    {
        var rule = new RuleDefinition(Guid.NewGuid(), typeKey, ruleKey, kind)
        {
            FieldKey = fieldKey,
            Condition = condition is null ? null : JsonNode.Parse(condition)!.AsObject(),
        };
        configure?.Invoke(rule);
        return rule;
    }
}
