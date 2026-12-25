using System.Text.Json.Nodes;

namespace Noetrum.Modules.Metadata.Contracts;

/// <summary>The storage family a type belongs to; every type in a lineage shares its root's family.</summary>
public enum BaseFamily
{
    WorkItem = 0,
    ConfigurationItem = 1,
    Record = 2,
}

/// <param name="Path">Record path, e.g. <c>ext.severity</c> or <c>title</c>; empty for record-level errors.</param>
/// <param name="Code">Machine-readable code: <c>required</c>, <c>invalid_type</c>, <c>unknown_field</c>, <c>rule</c>, ...</param>
public sealed record FieldError(string Path, string Code, string Message, string? RuleKey = null);

/// <summary>A value a business rule set during a save.</summary>
/// <param name="Path">Record path, e.g. <c>priority</c> or <c>ext.severity</c>.</param>
public sealed record RuleApplication(string RuleKey, string Path, JsonNode? Previous, JsonNode? Value);

/// <summary>The outcome of running a type's rules over a record about to be saved.</summary>
/// <param name="Record">The record with every rule-made change applied. Save this, not the input.</param>
/// <param name="Errors">Empty when the record may be saved.</param>
/// <param name="AppliedRules">Rule-made changes in the order they happened, for the timeline.</param>
public sealed record PreparedRecord(JsonObject Record, IReadOnlyList<FieldError> Errors, IReadOnlyList<RuleApplication> AppliedRules)
{
    public bool IsValid => Errors.Count == 0;
}

/// <param name="Lineage">Type keys from the root (e.g. <c>work_item</c>) down to this type.</param>
/// <param name="CoreTypeKey">The nearest core (code-defined) type in the lineage, e.g. <c>incident</c> for <c>security_incident</c>.</param>
public sealed record TypeSchemaInfo(string Key, string Name, BaseFamily Family, bool IsAbstract, IReadOnlyList<string> Lineage, string CoreTypeKey);

/// <summary>Type lookup and record validation for modules that store records of admin-extensible types.</summary>
public interface ITypeSchemaService
{
    Task<TypeSchemaInfo?> GetTypeAsync(string typeKey, CancellationToken cancellationToken);

    /// <summary>
    /// Runs the type's rules (defaults, calculated fields, before-save rules) and validates the result.
    /// <paramref name="record"/> holds core fields at the root and extension fields under <c>ext</c>;
    /// <paramref name="previous"/> is the stored state on update and <c>null</c> on create. Callers must
    /// save <see cref="PreparedRecord.Record"/> and re-validate any core field a rule changed.
    /// </summary>
    Task<PreparedRecord> PrepareAsync(string typeKey, JsonObject record, JsonObject? previous, CancellationToken cancellationToken);

    /// <summary>The type's effective lifecycle, or <c>null</c> if the type doesn't exist or its family has none.</summary>
    Task<LifecycleInfo?> GetLifecycleAsync(string typeKey, CancellationToken cancellationToken);
}
