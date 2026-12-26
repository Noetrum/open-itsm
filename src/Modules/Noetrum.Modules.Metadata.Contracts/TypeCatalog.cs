namespace Noetrum.Modules.Metadata.Contracts;

/// <summary>An extension field of a type, as other modules describe it (e.g. in the live OpenAPI document).</summary>
/// <param name="Type">The field type's name, e.g. <c>Text</c>, <c>Choice</c> or <c>DateTime</c>. Extensible: treat unknown names as any JSON value.</param>
/// <param name="IsRequired">Always required. Fields required only under a condition have <paramref name="RequiredWhen"/> set instead.</param>
/// <param name="MaxLength">Effective maximum length of text fields, including the default.</param>
/// <param name="Choices">Keys a choice field can be set to (its active values).</param>
public sealed record FieldSchemaInfo(
    string Key,
    string Label,
    string? Description,
    string Type,
    string DeclaredOn,
    bool IsRequired,
    bool RequiredWhen,
    int? MaxLength,
    IReadOnlyList<string> Choices,
    string? ReferenceTypeKey);

/// <summary>Read-only view of every type and its effective extension fields.</summary>
public interface ITypeCatalog
{
    Task<IReadOnlyList<TypeSchemaInfo>> ListTypesAsync(CancellationToken cancellationToken);

    /// <summary>The type's extension fields, inherited ones included, or <c>null</c> if the type doesn't exist.</summary>
    Task<IReadOnlyList<FieldSchemaInfo>?> GetFieldsAsync(string typeKey, CancellationToken cancellationToken);

    /// <summary>
    /// The active value keys a built-in choice field (<see cref="CoreTypeFields"/>) of the type can be set to, or <c>null</c>
    /// if the type doesn't exist or has no such choice field.
    /// </summary>
    Task<IReadOnlyList<string>?> GetCoreChoicesAsync(string typeKey, string path, CancellationToken cancellationToken);
}
