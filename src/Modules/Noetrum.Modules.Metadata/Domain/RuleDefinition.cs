using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Metadata.Domain;

/// <summary>
/// A business rule attached to a type and inherited by its descendants. A descendant overrides an
/// inherited rule by defining one with the same <see cref="RuleKey"/> (and <see cref="Kind"/>), or
/// switches it off with <see cref="IsDisabled"/>.
/// </summary>
[Audited("metadata.rule")]
public sealed class RuleDefinition
{
    public RuleDefinition(Guid id, string typeKey, string ruleKey, RuleKind kind)
    {
        Id = id;
        TypeKey = typeKey;
        RuleKey = ruleKey;
        Kind = kind;
    }

    public Guid Id { get; private init; }

    public string TypeKey { get; private init; }

    public string RuleKey { get; private init; }

    public RuleKind Kind { get; private init; }

    /// <summary>JSON Logic condition. <c>null</c> means "always" for kinds where it is optional.</summary>
    public JsonObject? Condition { get; set; }

    /// <summary>Error shown when a <see cref="RuleKind.Validation"/> rule fails.</summary>
    public string? Message { get; set; }

    /// <summary>Extension field the rule targets (or reports against, for validation); <c>null</c> for record-level rules.</summary>
    public string? FieldKey { get; set; }

    /// <summary>JSON Logic expression (or literal) for <see cref="RuleKind.Default"/> and <see cref="RuleKind.Calculated"/>.</summary>
    public JsonNode? Value { get; set; }

    /// <summary>Record path (e.g. <c>priority</c>, <c>ext.severity</c>) to JSON Logic expression, for <see cref="RuleKind.SetFields"/>.</summary>
    public JsonObject? Assignments { get; set; }

    /// <summary>The options a choice field accepts while an <see cref="RuleKind.AllowedOptions"/> rule applies.</summary>
    public List<string> AllowedOptions { get; set; } = [];

    public int Priority { get; set; }

    public bool IsDisabled { get; set; }

    /// <summary>Concurrency token (Postgres <c>xmin</c>), exposed as the rule's ETag.</summary>
    [AuditIgnore]
    public ulong Version { get; private set; }
}
