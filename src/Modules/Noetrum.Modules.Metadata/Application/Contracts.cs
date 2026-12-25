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

/// <param name="Condition">JSON Logic. Required for validation and visibility rules; optional ("always") otherwise.</param>
/// <param name="Message">Required for validation rules; not allowed on other kinds.</param>
/// <param name="FieldKey">Target extension field. Required for every kind except validation (optional) and set-fields (not allowed).</param>
/// <param name="Value">Default and calculated rules: the value, as a JSON Logic expression or literal.</param>
/// <param name="Assignments">Set-fields rules: record path (e.g. <c>priority</c>, <c>ext.severity</c>) to JSON Logic expression.</param>
/// <param name="AllowedOptions">Allowed-options rules: the subset of the field's options accepted while the rule applies.</param>
public sealed record AddRuleRequest(
    string RuleKey,
    JsonObject? Condition = null,
    string? Message = null,
    string? FieldKey = null,
    int Priority = 0,
    bool IsDisabled = false,
    RuleKind Kind = RuleKind.Validation,
    JsonNode? Value = null,
    JsonObject? Assignments = null,
    IReadOnlyList<string>? AllowedOptions = null);

/// <summary>Replaces a rule's definition. Its key and kind can't change.</summary>
public sealed record UpdateRuleRequest(
    JsonObject? Condition = null,
    string? Message = null,
    string? FieldKey = null,
    int Priority = 0,
    bool IsDisabled = false,
    JsonNode? Value = null,
    JsonObject? Assignments = null,
    IReadOnlyList<string>? AllowedOptions = null);

/// <param name="Previous">The stored record, to simulate an update; omit to simulate a create.</param>
public sealed record ValidateRecordRequest(JsonObject Record, JsonObject? Previous = null);

/// <param name="DraftRule">An unsaved rule to try. It replaces a rule with the same key; nothing is saved.</param>
public sealed record RuleDryRunRequest(JsonObject Record, JsonObject? Previous = null, AddRuleRequest? DraftRule = null);

/// <param name="Record">The record after rules ran: what would be saved.</param>
/// <param name="AppliedRules">Values rules set, in order.</param>
/// <param name="Form">Field state (required, read-only, hidden, allowed options) for the resulting record.</param>
public sealed record ValidateRecordResponse(
    bool IsValid,
    IReadOnlyList<FieldError> Errors,
    JsonObject Record,
    IReadOnlyList<RuleApplication> AppliedRules,
    FormStateDto Form);

public sealed record FormStateDto(
    IReadOnlyList<string> Required,
    IReadOnlyList<string> ReadOnly,
    IReadOnlyList<string> Hidden,
    IReadOnlyDictionary<string, IReadOnlyList<string>> AllowedOptions);

/// <summary>A rule as declared on one type, including disabled overrides.</summary>
public sealed record RuleDefinitionDto(
    string RuleKey,
    string TypeKey,
    RuleKind Kind,
    JsonObject? Condition,
    string? Message,
    string? FieldKey,
    JsonNode? Value,
    JsonObject? Assignments,
    IReadOnlyList<string> AllowedOptions,
    int Priority,
    bool IsDisabled);

public sealed record VersionedRule(RuleDefinitionDto Rule, uint Version);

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

public sealed record RuleDto(
    string RuleKey,
    string DeclaredOn,
    RuleKind Kind,
    JsonObject? Condition,
    string? Message,
    string? FieldKey,
    int Priority,
    JsonNode? Value,
    JsonObject? Assignments,
    IReadOnlyList<string> AllowedOptions);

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
    IReadOnlyList<RuleDto> Rules,
    IReadOnlyList<TypeWarningDto> Warnings);

/// <summary>
/// Advice about a type's configuration that doesn't block saving, e.g. a required field a visibility
/// rule can hide. Recomputed on every read, so it always reflects the current definitions.
/// </summary>
/// <param name="Code">Machine-readable, e.g. <c>hidden_required_field</c>.</param>
public sealed record TypeWarningDto(string Code, string Message, string? FieldKey, string? RuleKey);

public enum MetadataErrorKind
{
    Validation,
    NotFound,
    Conflict,
    PreconditionRequired,
    PreconditionFailed,
}

public sealed record MetadataError(MetadataErrorKind Kind, IReadOnlyDictionary<string, string[]> Errors)
{
    public static MetadataError Invalid(string field, string message) => new(MetadataErrorKind.Validation, new Dictionary<string, string[]> { [field] = [message] });

    public static MetadataError NotFound(string what) => new(MetadataErrorKind.NotFound, new Dictionary<string, string[]> { [string.Empty] = [what] });

    public static MetadataError Conflict(string field, string message) => new(MetadataErrorKind.Conflict, new Dictionary<string, string[]> { [field] = [message] });

    public static MetadataError PreconditionRequired { get; } = new(MetadataErrorKind.PreconditionRequired, new Dictionary<string, string[]> { [string.Empty] = ["Send the rule's ETag in If-Match."] });

    public static MetadataError PreconditionFailed { get; } = new(MetadataErrorKind.PreconditionFailed, new Dictionary<string, string[]> { [string.Empty] = ["The rule changed since you read it. Reload it and try again."] });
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
        [.. resolved.Rules.Select(r => new RuleDto(r.RuleKey, r.TypeKey, r.Kind, r.Condition, r.Message, r.FieldKey, r.Priority, r.Value, r.Assignments, r.AllowedOptions))],
        TypeWarnings.For(resolved));

    public static RuleDefinitionDto ToDto(this RuleDefinition r) =>
        new(r.RuleKey, r.TypeKey, r.Kind, r.Condition, r.Message, r.FieldKey, r.Value, r.Assignments, r.AllowedOptions, r.Priority, r.IsDisabled);

    public static FormStateDto ToDto(this Rules.FormState form) => new(
        [.. form.Required.Order(StringComparer.Ordinal)],
        [.. form.ReadOnly.Order(StringComparer.Ordinal)],
        [.. form.Hidden.Order(StringComparer.Ordinal)],
        form.AllowedOptions.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
}
