using System.Text.Json.Nodes;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Validation;

namespace Noetrum.Modules.Metadata.Application;

public sealed record CreateTypeRequest(string Key, string Name, string ParentKey, string? Description = null, bool IsAbstract = false);

public sealed record AddFieldRequest(
    string Key,
    string Label,
    FieldType Type,
    string? Description = null,
    bool IsRequired = false,
    JsonObject? RequiredWhen = null,
    IReadOnlyList<string>? Options = null,
    string? ReferenceTypeKey = null,
    int? MaxLength = null,
    bool IsIndexed = false,
    int SortOrder = 0);

public sealed record AddRuleRequest(
    string RuleKey,
    JsonObject Condition,
    string Message,
    string? FieldKey = null,
    int Priority = 0,
    bool IsDisabled = false);

public sealed record ValidateRecordRequest(JsonObject Record, JsonObject? Previous = null);

public sealed record ValidateRecordResponse(bool IsValid, IReadOnlyList<FieldError> Errors);

public sealed record TypeSummaryDto(string Key, string Name, string? Description, BaseFamily Family, string? ParentKey, bool IsAbstract, bool IsCore);

public sealed record FieldDto(
    string Key,
    string Label,
    string? Description,
    FieldType Type,
    string DeclaredOn,
    bool IsRequired,
    JsonObject? RequiredWhen,
    IReadOnlyList<string> Options,
    string? ReferenceTypeKey,
    int? MaxLength,
    bool IsIndexed);

public sealed record RuleDto(string RuleKey, string DeclaredOn, RuleKind Kind, JsonObject Condition, string Message, string? FieldKey, int Priority);

public sealed record ResolvedTypeDto(
    string Key,
    string Name,
    string? Description,
    BaseFamily Family,
    string? ParentKey,
    bool IsAbstract,
    bool IsCore,
    IReadOnlyList<string> Lineage,
    IReadOnlyList<FieldDto> Fields,
    IReadOnlyList<RuleDto> Rules);

public enum MetadataErrorKind
{
    Validation,
    NotFound,
    Conflict,
}

public sealed record MetadataError(MetadataErrorKind Kind, IReadOnlyDictionary<string, string[]> Errors)
{
    public static MetadataError Invalid(string field, string message) => new(MetadataErrorKind.Validation, new Dictionary<string, string[]> { [field] = [message] });

    public static MetadataError NotFound(string what) => new(MetadataErrorKind.NotFound, new Dictionary<string, string[]> { [string.Empty] = [what] });

    public static MetadataError Conflict(string field, string message) => new(MetadataErrorKind.Conflict, new Dictionary<string, string[]> { [field] = [message] });
}

public sealed record MetadataResult<T>(T? Value, MetadataError? Error)
{
    public bool IsSuccess => Error is null;

    public static implicit operator MetadataResult<T>(MetadataError error) => new(default, error);
}

public static class MetadataResult
{
    public static MetadataResult<T> Success<T>(T value) => new(value, null);
}

internal static class Mapping
{
    public static TypeSummaryDto ToSummary(this TypeNode node) =>
        new(node.Key, node.Name, node.Description, node.Family, node.ParentKey, node.IsAbstract, node.IsCore);

    public static ResolvedTypeDto ToDto(this ResolvedType resolved) => new(
        resolved.Type.Key,
        resolved.Type.Name,
        resolved.Type.Description,
        resolved.Type.Family,
        resolved.Type.ParentKey,
        resolved.Type.IsAbstract,
        resolved.Type.IsCore,
        resolved.Lineage,
        [.. resolved.Fields.Select(f => new FieldDto(f.Key, f.Label, f.Description, f.FieldType, f.TypeKey, f.IsRequired, f.RequiredWhen, f.Options, f.ReferenceTypeKey, f.MaxLength, f.IsIndexed))],
        [.. resolved.Rules.Select(r => new RuleDto(r.RuleKey, r.TypeKey, r.Kind, r.Condition, r.Message, r.FieldKey, r.Priority))]);
}
