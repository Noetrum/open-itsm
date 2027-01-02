using System.Text.Json.Nodes;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Validation;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Metadata.Application;

public sealed record CreateTypeRequest(string Key, string Name, string ParentKey, string? Description = null, bool IsAbstract = false);

/// <param name="Translations">The label, help text and own options in other languages, by language: <c>en</c>, <c>es</c>, <c>de</c> or <c>fr</c>.</param>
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
    int SortOrder = 0,
    string? ListKey = null,
    IReadOnlyDictionary<string, FieldTranslation>? Translations = null);

/// <summary>Replaces what can change about a type. Its key and parent can't.</summary>
/// <param name="IsAbstract">Can be turned off, but not on: records of the type may exist.</param>
public sealed record UpdateTypeRequest(string Name, string? Description = null, bool IsAbstract = false);

/// <summary>
/// Replaces what can change about a field. Its key, type, value list and referenced type can't, because records hold
/// values that depend on them.
/// </summary>
/// <param name="Options">For a choice field with its own options: the current ones, in any order, and any new ones. None can be removed.</param>
/// <param name="MaxLength">Can grow but not shrink, so every stored value still fits.</param>
/// <param name="Translations">Replaces all translations. Leave it out to keep them, or send an empty object to remove them.</param>
public sealed record UpdateFieldRequest(
    string Label,
    string? Description = null,
    bool IsRequired = false,
    JsonObject? RequiredWhen = null,
    IReadOnlyList<string>? Options = null,
    int? MaxLength = null,
    bool IsIndexed = false,
    int SortOrder = 0,
    IReadOnlyDictionary<string, FieldTranslation>? Translations = null);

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

public sealed record VersionedRule(RuleDefinitionDto Rule, ulong Version);

/// <summary>An admin-defined type as declared, without what it inherits.</summary>
public sealed record TypeDefinitionDto(string Key, string ParentKey, string Name, string? Description, bool IsAbstract);

public sealed record VersionedType(TypeDefinitionDto Type, ulong Version);

/// <summary>A field as declared on one type.</summary>
/// <param name="Translations">The texts in other languages, by language; <c>null</c> when there are none.</param>
public sealed record FieldDefinitionDto(
    string Key,
    string TypeKey,
    string Label,
    FieldType Type,
    string? Description,
    bool IsRequired,
    JsonObject? RequiredWhen,
    IReadOnlyList<string> Options,
    string? ListKey,
    string? ReferenceTypeKey,
    int? MaxLength,
    bool IsIndexed,
    int SortOrder,
    IReadOnlyDictionary<string, FieldTranslation>? Translations = null);

public sealed record VersionedField(FieldDefinitionDto Field, ulong Version);

public sealed record TypeSummaryDto(string Key, string Name, string? Description, BaseFamily Family, string? ParentKey, bool IsAbstract, bool IsCore);

/// <param name="Translations">The label and help text in other languages, by language; <c>null</c> when there are none.</param>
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
    bool IsIndexed,
    string? ListKey,
    IReadOnlyList<ChoiceDto> Choices,
    IReadOnlyDictionary<string, FieldTranslation>? Translations = null);

/// <summary>A value a choice field accepts. Inactive values are only kept by records that already have them.</summary>
/// <param name="ParentKey">For dependent choices (subcategories): offer it only when the parent field has this value.</param>
/// <param name="Translations">The label in other languages, by language; <c>null</c> when there are none.</param>
public sealed record ChoiceDto(string Key, string Label, bool IsActive, string? ParentKey = null, IReadOnlyDictionary<string, string>? Translations = null);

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
    IReadOnlyList<TypeWarningDto> Warnings,
    LifecycleDto? Lifecycle,
    IReadOnlyList<CoreFieldDto> CoreFields);

/// <summary>An ITIL field built into the type's core type (stored at the record root, not under <c>ext</c>).</summary>
/// <param name="Kind"><c>Choice</c>, <c>Level</c>, <c>Boolean</c>, <c>LongText</c>, <c>Person</c> or <c>DateTime</c>; more may be added.</param>
/// <param name="ParentPath">For dependent choices: offer only the choices whose parent key equals this field's value.</param>
/// <param name="Levels">For levels: the allowed numbers and their labels, most severe first.</param>
/// <param name="RequiredToResolve">Must have a value before the item moves to a Resolved or Closed status.</param>
/// <param name="NotBeforePath">For date-times: the field this one can't be earlier than (planned end → planned start).</param>
public sealed record CoreFieldDto(
    string Path,
    string Label,
    CoreFieldKind Kind,
    string? ListKey,
    string? ParentPath,
    IReadOnlyList<FieldLevel> Levels,
    int? MaxLength,
    bool RequiredToResolve,
    IReadOnlyList<ChoiceDto> Choices,
    string? NotBeforePath);

/// <param name="Key">Stable key stored on records; never changes.</param>
/// <param name="SortOrder">Display order; when omitted, the value's position in the request.</param>
/// <param name="StateCategory">Required for lists used as lifecycle statuses.</param>
/// <param name="ParentKey">For dependent lists, such as subcategories: the key of the value (category) this one belongs under.</param>
/// <param name="Translations">The label in other languages, by language. Leave it out to keep a value's translations, or send an empty object to remove them.</param>
public sealed record ValueListItemRequest(string Key, string Label, int? SortOrder = null, bool IsActive = true, StateCategory? StateCategory = null, string? ParentKey = null, IReadOnlyDictionary<string, string>? Translations = null);

public sealed record CreateValueListRequest(string Key, string Name, string? Description = null, IReadOnlyList<ValueListItemRequest>? Items = null);

/// <summary>Replaces a list's name, description and values. Existing values can't be removed; set <c>isActive</c> to false instead.</summary>
public sealed record UpdateValueListRequest(string Name, string? Description = null, IReadOnlyList<ValueListItemRequest>? Items = null);

/// <summary>The list's new key. Fields and lifecycles that use the list move with it.</summary>
public sealed record RenameValueListRequest(string Key);

public sealed record ValueListSummaryDto(string Key, string Name, string? Description, bool IsCore, int ValueCount);

/// <param name="UsedBy">Fields and lifecycles using the list, e.g. <c>field incident.category</c>.</param>
/// <param name="ParentListKey">For dependent lists, such as subcategories: the list its values' parent keys come from.</param>
public sealed record ValueListDto(
    string Key,
    string Name,
    string? Description,
    bool IsCore,
    IReadOnlyList<ListValueDto> Values,
    IReadOnlyList<string> UsedBy,
    string? ParentListKey = null);

/// <param name="Translations">The label in other languages, by language; <c>null</c> when there are none.</param>
public sealed record ListValueDto(string Key, string Label, int SortOrder, bool IsActive, StateCategory? StateCategory, string? ParentKey = null, IReadOnlyDictionary<string, string>? Translations = null);

/// <param name="Version">The ETag version; <c>null</c> for built-in lists, which can't be changed.</param>
public sealed record VersionedValueList(ValueListDto List, ulong? Version);

/// <param name="Transitions">Status key to the statuses it may move to. Statuses without an entry are final.</param>
public sealed record SetLifecycleRequest(string StatusListKey, string InitialStatus, IReadOnlyDictionary<string, IReadOnlyList<string>>? Transitions = null);

/// <summary>A type's effective lifecycle: its own, the nearest ancestor's, or the built-in default.</summary>
/// <param name="DeclaredOn">The type that defines it; for the built-in default, <c>work_item</c> with <c>isCore</c> true.</param>
public sealed record LifecycleDto(
    string DeclaredOn,
    bool IsCore,
    string StatusListKey,
    string InitialStatus,
    IReadOnlyList<ListValueDto> Statuses,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Transitions);

/// <param name="Version">The ETag version when the lifecycle is declared on the requested type; otherwise <c>null</c>.</param>
public sealed record VersionedLifecycle(LifecycleDto Lifecycle, ulong? Version);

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

    public static MetadataError PreconditionRequired { get; } = new(MetadataErrorKind.PreconditionRequired, new Dictionary<string, string[]> { [string.Empty] = ["Send the current ETag in If-Match."] });

    public static MetadataError PreconditionFailed { get; } = new(MetadataErrorKind.PreconditionFailed, new Dictionary<string, string[]> { [string.Empty] = ["It changed since you read it. Reload it and try again."] });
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
        [.. resolved.Fields.Select(f => f.ToDto(resolved))],
        [.. resolved.Rules.Select(r => new RuleDto(r.RuleKey, r.TypeKey, r.Kind, r.Condition, r.Message, r.FieldKey, r.Priority, r.Value, r.Assignments, r.AllowedOptions))],
        TypeWarnings.For(resolved),
        resolved.Lifecycle?.ToDto(),
        [.. resolved.CoreFields.Select(f => new CoreFieldDto(
            f.Path, f.Label, f.Kind, f.ListKey, f.ParentPath, f.Levels ?? [], f.MaxLength, f.RequiredToResolve,
            [.. resolved.ChoicesFor(f).Select(c => new ChoiceDto(c.Key, c.Label, c.IsActive, c.ParentKey, c.Translations))], f.NotBeforePath))]);

    private static FieldDto ToDto(this FieldDefinition f, ResolvedType resolved)
    {
        var translations = Translations.OfField(f.Translations);
        return new FieldDto(
            f.Key, f.Label, f.Description, f.FieldType, f.TypeKey, f.IsRequired, f.RequiredWhen, f.Options, f.ReferenceTypeKey, f.MaxLength, f.IsIndexed, f.ListKey,
            f.FieldType is FieldType.Choice or FieldType.MultiChoice
                ? [.. resolved.ChoicesFor(f).Select(c => new ChoiceDto(c.Key, c.Label, c.IsActive, Translations: c.Translations ?? Translations.OfOption(translations, c.Key)))]
                : [],
            translations);
    }

    public static LifecycleDto ToDto(this LifecycleSnapshot lifecycle) => new(
        lifecycle.DeclaredOn,
        lifecycle.IsCore,
        lifecycle.Statuses.Key,
        lifecycle.InitialStatus,
        [.. lifecycle.Statuses.Values.Select(ToDto)],
        lifecycle.Transitions.OrderBy(t => t.Key, StringComparer.Ordinal).ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal));

    public static ListValueDto ToDto(this ListValue value) => new(value.Key, value.Label, value.SortOrder, value.IsActive, value.StateCategory, value.ParentKey, value.Translations);

    public static ValueListSummaryDto ToSummary(this ListSnapshot list) => new(list.Key, list.Name, list.Description, list.IsCore, list.Values.Count);

    public static ValueListDto ToDto(this ListSnapshot list, IReadOnlyList<string> usedBy) =>
        new(list.Key, list.Name, list.Description, list.IsCore, [.. list.Values.Select(ToDto)], usedBy, CoreTypeFields.ParentListOf(list.Key));

    public static TypeDefinitionDto ToDto(this TypeDefinition t) => new(t.Key, t.ParentKey, t.Name, t.Description, t.IsAbstract);

    public static FieldDefinitionDto ToDto(this FieldDefinition f) =>
        new(f.Key, f.TypeKey, f.Label, f.FieldType, f.Description, f.IsRequired, f.RequiredWhen, f.Options, f.ListKey, f.ReferenceTypeKey, f.MaxLength, f.IsIndexed, f.SortOrder, Translations.OfField(f.Translations));

    public static RuleDefinitionDto ToDto(this RuleDefinition r) =>
        new(r.RuleKey, r.TypeKey, r.Kind, r.Condition, r.Message, r.FieldKey, r.Value, r.Assignments, r.AllowedOptions, r.Priority, r.IsDisabled);

    public static FormStateDto ToDto(this Rules.FormState form) => new(
        [.. form.Required.Order(StringComparer.Ordinal)],
        [.. form.ReadOnly.Order(StringComparer.Ordinal)],
        [.. form.Hidden.Order(StringComparer.Ordinal)],
        form.AllowedOptions.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
}
