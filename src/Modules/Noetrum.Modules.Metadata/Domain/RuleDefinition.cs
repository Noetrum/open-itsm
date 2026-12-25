using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Metadata.Domain;

/// <summary>
/// A business rule attached to a type and inherited by its descendants. A descendant overrides an
/// inherited rule by defining one with the same <see cref="RuleKey"/>, or switches it off with
/// <see cref="IsDisabled"/>.
/// </summary>
[Audited("metadata.rule")]
public sealed class RuleDefinition
{
    public RuleDefinition(Guid id, string typeKey, string ruleKey, RuleKind kind, JsonObject condition, string message)
    {
        Id = id;
        TypeKey = typeKey;
        RuleKey = ruleKey;
        Kind = kind;
        Condition = condition;
        Message = message;
    }

    public Guid Id { get; private init; }

    public string TypeKey { get; private init; }

    public string RuleKey { get; private init; }

    public RuleKind Kind { get; private init; }

    public JsonObject Condition { get; set; }

    public string Message { get; set; }

    /// <summary>Extension field the error is reported against; <c>null</c> for record-level errors.</summary>
    public string? FieldKey { get; set; }

    public int Priority { get; set; }

    public bool IsDisabled { get; set; }
}
