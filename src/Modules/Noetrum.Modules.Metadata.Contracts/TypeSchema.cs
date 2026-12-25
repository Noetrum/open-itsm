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

/// <param name="Lineage">Type keys from the root (e.g. <c>work_item</c>) down to this type.</param>
/// <param name="CoreTypeKey">The nearest core (code-defined) type in the lineage, e.g. <c>incident</c> for <c>security_incident</c>.</param>
public sealed record TypeSchemaInfo(string Key, string Name, BaseFamily Family, bool IsAbstract, IReadOnlyList<string> Lineage, string CoreTypeKey);

/// <summary>Type lookup and record validation for modules that store records of admin-extensible types.</summary>
public interface ITypeSchemaService
{
    Task<TypeSchemaInfo?> GetTypeAsync(string typeKey, CancellationToken cancellationToken);

    /// <summary>
    /// Validates extension data and business rules. <paramref name="record"/> holds core fields at the
    /// root and extension fields under <c>ext</c>; <paramref name="previous"/> is the prior state on update.
    /// </summary>
    Task<IReadOnlyList<FieldError>> ValidateAsync(string typeKey, JsonObject record, JsonObject? previous, CancellationToken cancellationToken);
}
