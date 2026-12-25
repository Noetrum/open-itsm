using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Validation;

namespace Noetrum.Modules.Metadata.Application;

/// <summary>Reads and changes type metadata. Every change is validated against the whole hierarchy before it is saved.</summary>
public sealed partial class MetadataService(
    MetadataDbContext db,
    TypeRegistry registry,
    JsonLogicEvaluator evaluator,
    RecordValidator validator,
    TimeProvider timeProvider,
    ILogger<MetadataService> logger)
{
    public const int MaxOptions = 500;
    public const int MaxOptionLength = 100;

    public async Task<IReadOnlyList<TypeSummaryDto>> ListTypesAsync(CancellationToken cancellationToken)
    {
        var hierarchy = await registry.GetAsync(cancellationToken);
        return [.. hierarchy.Types.Select(t => t.ToSummary())];
    }

    public async Task<ResolvedTypeDto?> GetTypeAsync(string key, CancellationToken cancellationToken)
    {
        var hierarchy = await registry.GetAsync(cancellationToken);
        return hierarchy.TryResolve(key, out var resolved) ? resolved.ToDto() : null;
    }

    public async Task<MetadataResult<ResolvedTypeDto>> CreateTypeAsync(CreateTypeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Invalid(ValidateKey(request.Key, "key"), ValidateText(request.Name, "name", 100, required: true), ValidateText(request.Description, "description", 1000, required: false)) is { } invalid)
        {
            return invalid;
        }

        var hierarchy = await registry.GetAsync(cancellationToken);
        if (hierarchy.TryGet(request.Key, out _))
        {
            return MetadataError.Conflict("key", $"A type with key '{request.Key}' already exists.");
        }

        if (!hierarchy.TryGet(request.ParentKey, out var parent))
        {
            return MetadataError.Invalid("parentKey", $"Parent type '{request.ParentKey}' does not exist.");
        }

        var type = new TypeDefinition(NewId(), request.Key, request.Name.Trim(), request.Description?.Trim(), parent.Key, parent.Family, request.IsAbstract);
        db.Types.Add(type);
        await db.SaveChangesAsync(cancellationToken);
        registry.Invalidate();

        LogTypeCreated(logger, type.Key, parent.Key);
        return MetadataResult.Success((await GetTypeAsync(type.Key, cancellationToken))!);
    }

    public async Task<MetadataResult<ResolvedTypeDto>> AddFieldAsync(string typeKey, AddFieldRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var hierarchy = await registry.GetAsync(cancellationToken);
        if (!hierarchy.TryResolve(typeKey, out var resolved))
        {
            return MetadataError.NotFound($"Type '{typeKey}' does not exist.");
        }

        if (Invalid(
                ValidateKey(request.Key, "key"),
                ValidateText(request.Label, "label", 100, required: true),
                ValidateText(request.Description, "description", 1000, required: false),
                ValidateFieldShape(request, hierarchy),
                ValidateCondition(request.RequiredWhen, "requiredWhen")) is { } invalid)
        {
            return invalid;
        }

        // A field key must be unique across the type's ancestors and descendants, because they share records' ext data.
        var clash = hierarchy.SelfAndDescendants(typeKey)
            .Select(k => hierarchy.TryResolve(k, out var r) ? r : null)
            .SelectMany(r => r!.Fields)
            .Concat(resolved.Fields)
            .FirstOrDefault(f => f.Key == request.Key);
        if (clash is not null)
        {
            return MetadataError.Conflict("key", $"Field '{request.Key}' is already defined on '{clash.TypeKey}' in this type's hierarchy.");
        }

        var field = new FieldDefinition(NewId(), typeKey, request.Key, request.Label.Trim(), request.Type)
        {
            Description = request.Description?.Trim(),
            IsRequired = request.IsRequired,
            RequiredWhen = request.RequiredWhen,
            Options = [.. request.Options ?? []],
            ReferenceTypeKey = request.ReferenceTypeKey,
            MaxLength = request.MaxLength,
            IsIndexed = request.IsIndexed,
            SortOrder = request.SortOrder,
        };

        db.Fields.Add(field);
        await db.SaveChangesAsync(cancellationToken);
        registry.Invalidate();

        LogFieldAdded(logger, field.Key, typeKey, field.FieldType);
        return MetadataResult.Success((await GetTypeAsync(typeKey, cancellationToken))!);
    }

    public async Task<MetadataResult<ResolvedTypeDto>> AddRuleAsync(string typeKey, AddRuleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var hierarchy = await registry.GetAsync(cancellationToken);
        if (!hierarchy.TryResolve(typeKey, out var resolved))
        {
            return MetadataError.NotFound($"Type '{typeKey}' does not exist.");
        }

        if (Invalid(
                ValidateKey(request.RuleKey, "ruleKey"),
                ValidateText(request.Message, "message", 500, required: true),
                request.Condition is null ? ("condition", "Condition is required.") : ValidateCondition(request.Condition, "condition")) is { } invalid)
        {
            return invalid;
        }

        if (request.FieldKey is not null && resolved.Fields.All(f => f.Key != request.FieldKey))
        {
            return MetadataError.Invalid("fieldKey", $"'{request.FieldKey}' is not a field of '{typeKey}'.");
        }

        if (await RuleExistsOnTypeAsync(typeKey, request.RuleKey, cancellationToken))
        {
            return MetadataError.Conflict("ruleKey", $"Rule '{request.RuleKey}' is already defined on '{typeKey}'.");
        }

        var overridesInherited = resolved.Lineage.SkipLast(1).Any(ancestor => RuleDefinedOn(hierarchy, ancestor, request.RuleKey));
        if (request.IsDisabled && !overridesInherited)
        {
            return MetadataError.Invalid("isDisabled", $"Rule '{request.RuleKey}' is not inherited, so there is nothing to disable.");
        }

        var rule = new RuleDefinition(NewId(), typeKey, request.RuleKey, RuleKind.Validation, request.Condition!, request.Message.Trim())
        {
            FieldKey = request.FieldKey,
            Priority = request.Priority,
            IsDisabled = request.IsDisabled,
        };

        db.Rules.Add(rule);
        await db.SaveChangesAsync(cancellationToken);
        registry.Invalidate();

        LogRuleAdded(logger, rule.RuleKey, typeKey, overridesInherited, rule.IsDisabled);
        return MetadataResult.Success((await GetTypeAsync(typeKey, cancellationToken))!);
    }

    public async Task<MetadataResult<ValidateRecordResponse>> ValidateRecordAsync(string typeKey, ValidateRecordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var hierarchy = await registry.GetAsync(cancellationToken);
        if (!hierarchy.TryResolve(typeKey, out var resolved))
        {
            return MetadataError.NotFound($"Type '{typeKey}' does not exist.");
        }

        if (request.Record is null)
        {
            return MetadataError.Invalid("record", "Record is required.");
        }

        var errors = validator.Validate(resolved, request.Record, request.Previous);
        return MetadataResult.Success(new ValidateRecordResponse(errors.Count == 0, errors));
    }

    private Task<bool> RuleExistsOnTypeAsync(string typeKey, string ruleKey, CancellationToken cancellationToken) =>
        db.Rules.AnyAsync(r => r.TypeKey == typeKey && r.RuleKey == ruleKey, cancellationToken);

    private static bool RuleDefinedOn(TypeHierarchy hierarchy, string typeKey, string ruleKey) =>
        hierarchy.TryResolve(typeKey, out var ancestor) && ancestor.Rules.Any(r => r.RuleKey == ruleKey);

    private (string Field, string Message)? ValidateCondition(JsonObject? condition, string field)
    {
        if (condition is null)
        {
            return null;
        }

        var unknown = evaluator.FindUnknownOperators(condition);
        return unknown.Count == 0 ? null : (field, $"Unknown operators: {string.Join(", ", unknown)}.");
    }

    private static (string Field, string Message)? ValidateFieldShape(AddFieldRequest request, TypeHierarchy hierarchy)
    {
        var isChoice = request.Type is FieldType.Choice or FieldType.MultiChoice;
        var options = request.Options ?? [];

        if (isChoice)
        {
            if (options.Count == 0 || options.Count > MaxOptions)
            {
                return ("options", $"Choice fields need between 1 and {MaxOptions} options.");
            }

            if (options.Any(o => string.IsNullOrWhiteSpace(o) || o.Length > MaxOptionLength) || options.Distinct(StringComparer.Ordinal).Count() != options.Count)
            {
                return ("options", $"Options must be distinct, non-empty and at most {MaxOptionLength} characters.");
            }
        }
        else if (options.Count > 0)
        {
            return ("options", "Only choice fields can have options.");
        }

        if (request.Type == FieldType.Reference)
        {
            if (request.ReferenceTypeKey is null || !hierarchy.TryGet(request.ReferenceTypeKey, out _))
            {
                return ("referenceTypeKey", "Reference fields need an existing referenceTypeKey.");
            }
        }
        else if (request.ReferenceTypeKey is not null)
        {
            return ("referenceTypeKey", "Only reference fields can have a referenceTypeKey.");
        }

        if (request.MaxLength is { } max)
        {
            if (request.Type is not (FieldType.Text or FieldType.LongText))
            {
                return ("maxLength", "Only text fields can have a maxLength.");
            }

            if (max < 1 || max > RecordValidator.DefaultLongTextMaxLength)
            {
                return ("maxLength", $"maxLength must be between 1 and {RecordValidator.DefaultLongTextMaxLength}.");
            }
        }

        if (request.IsRequired && request.RequiredWhen is not null)
        {
            return ("requiredWhen", "Use either isRequired or requiredWhen, not both.");
        }

        return null;
    }

    private static (string Field, string Message)? ValidateKey(string? key, string field) =>
        key is not null && KeyPattern().IsMatch(key)
            ? null
            : (field, "Keys must be 2-63 characters: lowercase letters, digits and underscores, starting with a letter.");

    private static (string Field, string Message)? ValidateText(string? value, string field, int maxLength, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return required ? (field, $"{field} is required.") : null;
        }

        return value.Length > maxLength ? (field, $"{field} must be at most {maxLength} characters.") : null;
    }

    private static MetadataError? Invalid(params (string Field, string Message)?[] checks)
    {
        var errors = checks
            .Where(c => c is not null)
            .GroupBy(c => c!.Value.Field, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(c => c!.Value.Message).ToArray(), StringComparer.Ordinal);

        return errors.Count == 0 ? null : new MetadataError(MetadataErrorKind.Validation, errors);
    }

    private Guid NewId() => Guid.CreateVersion7(timeProvider.GetUtcNow());

    [GeneratedRegex("^[a-z][a-z0-9_]{1,62}$")]
    private static partial Regex KeyPattern();

    [LoggerMessage(EventId = 3200, Level = LogLevel.Information, Message = "Created type {TypeKey} deriving from {ParentKey}")]
    private static partial void LogTypeCreated(ILogger logger, string typeKey, string parentKey);

    [LoggerMessage(EventId = 3201, Level = LogLevel.Information, Message = "Added {FieldType} field {FieldKey} to type {TypeKey}")]
    private static partial void LogFieldAdded(ILogger logger, string fieldKey, string typeKey, FieldType fieldType);

    [LoggerMessage(EventId = 3202, Level = LogLevel.Information, Message = "Added rule {RuleKey} to type {TypeKey} (overrides inherited: {Overrides}, disabled: {Disabled})")]
    private static partial void LogRuleAdded(ILogger logger, string ruleKey, string typeKey, bool overrides, bool disabled);
}
