using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Rules;
using Noetrum.Modules.Metadata.Validation;
using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.Modules.Metadata.Application;

/// <summary>Reads and changes type metadata. Every change is validated against the whole hierarchy before it is saved.</summary>
public sealed partial class MetadataService(
    MetadataDbContext db,
    TypeRegistry registry,
    JsonLogicEvaluator evaluator,
    RuleEngine rules,
    TimeProvider timeProvider,
    ILogger<MetadataService> logger)
{
    public const int MaxOptions = 500;
    public const int MaxOptionLength = 100;
    public const int MaxAssignments = 20;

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
        return MetadataResult.Success(WithWarningsLogged((await GetTypeAsync(typeKey, cancellationToken))!));
    }

    public async Task<MetadataResult<ResolvedTypeDto>> AddRuleAsync(string typeKey, AddRuleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var hierarchy = await registry.GetAsync(cancellationToken);
        if (!hierarchy.TryResolve(typeKey, out var resolved))
        {
            return MetadataError.NotFound($"Type '{typeKey}' does not exist.");
        }

        var spec = RuleSpec.From(request);
        if (Invalid(ValidateKey(request.RuleKey, "ruleKey")) is { } badKey)
        {
            return badKey;
        }

        if (await RuleExistsOnTypeAsync(typeKey, request.RuleKey, cancellationToken))
        {
            return MetadataError.Conflict("ruleKey", $"Rule '{request.RuleKey}' is already defined on '{typeKey}'.");
        }

        if (ValidateRule(hierarchy, resolved, request.RuleKey, request.Kind, spec) is { } invalid)
        {
            return invalid;
        }

        var rule = new RuleDefinition(NewId(), typeKey, request.RuleKey, request.Kind);
        spec.ApplyTo(rule);

        db.Rules.Add(rule);
        await db.SaveChangesAsync(cancellationToken);
        registry.Invalidate();

        LogRuleAdded(logger, rule.RuleKey, rule.Kind, typeKey, OverridesInherited(hierarchy, resolved, rule.RuleKey) is not null, rule.IsDisabled);
        return MetadataResult.Success(WithWarningsLogged((await GetTypeAsync(typeKey, cancellationToken))!));
    }

    public async Task<VersionedRule?> GetRuleAsync(string typeKey, string ruleKey, CancellationToken cancellationToken) =>
        await db.Rules.AsNoTracking()
            .Where(r => r.TypeKey == typeKey && r.RuleKey == ruleKey)
            .Select(r => new { Rule = r, r.Version })
            .SingleOrDefaultAsync(cancellationToken) is { } found
            ? new VersionedRule(found.Rule.ToDto(), found.Version)
            : null;

    public async Task<MetadataResult<VersionedRule>> UpdateRuleAsync(string typeKey, string ruleKey, UpdateRuleRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (rule, error) = await FindRuleForWriteAsync(typeKey, ruleKey, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var hierarchy = await registry.GetAsync(cancellationToken);
        if (!hierarchy.TryResolve(typeKey, out var resolved))
        {
            return MetadataError.NotFound($"Type '{typeKey}' does not exist.");
        }

        var spec = RuleSpec.From(request);
        if (ValidateRule(hierarchy, resolved, ruleKey, rule!.Kind, spec) is { } invalid)
        {
            return invalid;
        }

        spec.ApplyTo(rule);
        if (await SaveRuleChangesAsync(rule, ruleKey, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogRuleUpdated(logger, ruleKey, typeKey);
        WithWarningsLogged((await GetTypeAsync(typeKey, cancellationToken))!);
        return MetadataResult.Success((await GetRuleAsync(typeKey, ruleKey, cancellationToken))!);
    }

    /// <summary>Deletes a rule. Deleting an override brings the inherited rule back into effect.</summary>
    public async Task<MetadataResult<bool>> DeleteRuleAsync(string typeKey, string ruleKey, string? ifMatch, CancellationToken cancellationToken)
    {
        var (rule, error) = await FindRuleForWriteAsync(typeKey, ruleKey, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        db.Rules.Remove(rule!);
        if (await SaveRuleChangesAsync(rule!, ruleKey, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogRuleDeleted(logger, ruleKey, typeKey);
        return MetadataResult.Success(true);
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

        return MetadataResult.Success(Evaluate(resolved, request.Record, request.Previous));
    }

    /// <summary>Runs a type's rules over a sample record, optionally with an unsaved draft rule. Nothing is saved.</summary>
    public async Task<MetadataResult<ValidateRecordResponse>> DryRunAsync(string typeKey, RuleDryRunRequest request, CancellationToken cancellationToken)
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

        if (request.DraftRule is { } draft)
        {
            var spec = RuleSpec.From(draft);
            if (Invalid(ValidateKey(draft.RuleKey, "draftRule.ruleKey")) is { } badKey)
            {
                return badKey;
            }

            if (ValidateRule(hierarchy, resolved, draft.RuleKey, draft.Kind, spec, "draftRule.") is { } invalid)
            {
                return invalid;
            }

            var rule = new RuleDefinition(Guid.Empty, typeKey, draft.RuleKey, draft.Kind);
            spec.ApplyTo(rule);
            resolved = resolved with
            {
                Rules = [.. resolved.Rules
                    .Where(r => r.RuleKey != draft.RuleKey)
                    .Concat(rule.IsDisabled ? [] : [rule])
                    .OrderBy(r => r.Priority)
                    .ThenBy(r => r.RuleKey, StringComparer.Ordinal)],
            };
        }

        LogDryRun(logger, typeKey, request.DraftRule?.RuleKey);
        return MetadataResult.Success(Evaluate(resolved, request.Record, request.Previous));
    }

    private ValidateRecordResponse Evaluate(ResolvedType resolved, JsonObject record, JsonObject? previous)
    {
        var prepared = rules.Prepare(resolved, record, previous);
        var form = rules.EvaluateForm(resolved, prepared.Record, previous);
        return new ValidateRecordResponse(prepared.IsValid, prepared.Errors, prepared.Record, prepared.AppliedRules, form.ToDto());
    }

    private async Task<(RuleDefinition? Rule, MetadataError? Error)> FindRuleForWriteAsync(string typeKey, string ruleKey, string? ifMatch, CancellationToken cancellationToken)
    {
        var rule = await db.Rules.SingleOrDefaultAsync(r => r.TypeKey == typeKey && r.RuleKey == ruleKey, cancellationToken);
        if (rule is null)
        {
            return (null, MetadataError.NotFound($"Rule '{ruleKey}' is not defined on '{typeKey}'."));
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return (null, MetadataError.PreconditionRequired);
        }

        if (!EntityTag.TryParse(ifMatch, out var expected) || expected != rule.Version)
        {
            LogRuleConflict(logger, ruleKey, typeKey);
            return (null, MetadataError.PreconditionFailed);
        }

        // The UPDATE/DELETE carries "WHERE xmin = <If-Match>", so a concurrent write is caught by the database.
        db.Entry(rule).Property(r => r.Version).OriginalValue = expected;
        return (rule, null);
    }

    private async Task<MetadataError?> SaveRuleChangesAsync(RuleDefinition rule, string ruleKey, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            LogRuleConflict(logger, ruleKey, rule.TypeKey);
            return MetadataError.PreconditionFailed;
        }

        registry.Invalidate();
        return null;
    }

    /// <summary>Logs configuration warnings after a change so they show up in operations too, not just in the API.</summary>
    private ResolvedTypeDto WithWarningsLogged(ResolvedTypeDto type)
    {
        foreach (var warning in type.Warnings)
        {
            LogTypeWarning(logger, type.Key, warning.Code, warning.FieldKey, warning.RuleKey);
        }

        return type;
    }

    private Task<bool> RuleExistsOnTypeAsync(string typeKey, string ruleKey, CancellationToken cancellationToken) =>
        db.Rules.AnyAsync(r => r.TypeKey == typeKey && r.RuleKey == ruleKey, cancellationToken);

    /// <summary>The nearest ancestor's declaration of this rule key (possibly disabled), if the type would override one.</summary>
    private static RuleDefinition? OverridesInherited(TypeHierarchy hierarchy, ResolvedType resolved, string ruleKey) =>
        resolved.Lineage.SkipLast(1).Reverse()
            .Select(ancestor => hierarchy.DeclaredRules(ancestor).FirstOrDefault(r => r.RuleKey == ruleKey))
            .FirstOrDefault(r => r is not null);

    /// <summary>Checks a rule definition against its kind and the type hierarchy it will join.</summary>
    private MetadataError? ValidateRule(TypeHierarchy hierarchy, ResolvedType resolved, string ruleKey, RuleKind kind, RuleSpec spec, string prefix = "")
    {
        if (!Enum.IsDefined(kind))
        {
            return MetadataError.Invalid(prefix + "kind", "Unknown rule kind.");
        }

        var typeKey = resolved.Type.Key;
        var inherited = OverridesInherited(hierarchy, resolved, ruleKey);
        if (inherited is not null && inherited.Kind != kind)
        {
            return MetadataError.Invalid(prefix + "kind", $"Rule '{ruleKey}' is inherited as a {inherited.Kind} rule; an override must have the same kind.");
        }

        var clashing = hierarchy.SelfAndDescendants(typeKey)
            .Where(k => k != typeKey)
            .SelectMany(hierarchy.DeclaredRules)
            .FirstOrDefault(r => r.RuleKey == ruleKey && r.Kind != kind);
        if (clashing is not null)
        {
            return MetadataError.Conflict(prefix + "kind", $"'{clashing.TypeKey}' overrides '{ruleKey}' as a {clashing.Kind} rule; a rule and its overrides must have the same kind.");
        }

        // A disabled override needs nothing else.
        if (spec.IsDisabled)
        {
            return inherited is null
                ? MetadataError.Invalid(prefix + "isDisabled", $"Rule '{ruleKey}' is not inherited, so there is nothing to disable.")
                : null;
        }

        var checks = new List<(string Field, string Message)?>
        {
            ValidateText(spec.Message, prefix + "message", 500, required: kind == RuleKind.Validation),
            ValidateCondition(spec.Condition, prefix + "condition"),
            ValidateCondition(spec.Value, prefix + "value"),
        };

        if (kind is RuleKind.Validation or RuleKind.Visible && spec.Condition is null)
        {
            checks.Add((prefix + "condition", $"{kind} rules need a condition."));
        }

        checks.Add(Disallowed(kind != RuleKind.Validation && spec.Message is not null, prefix + "message", "Only validation rules have a message."));
        checks.Add(Disallowed(kind is not (RuleKind.Default or RuleKind.Calculated) && spec.Value is not null, prefix + "value", "Only default and calculated rules have a value."));
        checks.Add(Disallowed(kind != RuleKind.SetFields && spec.Assignments is not null, prefix + "assignments", "Only set-fields rules have assignments."));
        checks.Add(Disallowed(kind != RuleKind.AllowedOptions && spec.AllowedOptions.Count > 0, prefix + "allowedOptions", "Only allowed-options rules have allowed options."));

        if (Invalid([.. checks]) is { } invalid)
        {
            return invalid;
        }

        var field = spec.FieldKey is null ? null : resolved.Fields.FirstOrDefault(f => f.Key == spec.FieldKey);
        if (spec.FieldKey is not null && field is null)
        {
            return MetadataError.Invalid(prefix + "fieldKey", $"'{spec.FieldKey}' is not a field of '{typeKey}'.");
        }

        var inScope = RulesInScope(hierarchy, typeKey, ruleKey);
        switch (kind)
        {
            case RuleKind.SetFields:
                return spec.FieldKey is not null
                    ? MetadataError.Invalid(prefix + "fieldKey", "Set-fields rules name their targets in assignments, not fieldKey.")
                    : ValidateAssignments(resolved, spec.Assignments, inScope, prefix);

            case RuleKind.Validation:
                return null;

            default:
                if (field is null)
                {
                    return MetadataError.Invalid(prefix + "fieldKey", $"{kind} rules need a fieldKey.");
                }

                if (kind is RuleKind.Default or RuleKind.Calculated && spec.Value is null)
                {
                    return MetadataError.Invalid(prefix + "value", $"{kind} rules need a value.");
                }

                if (kind == RuleKind.Calculated
                    && inScope.FirstOrDefault(r => r.Kind == RuleKind.SetFields && Targets(r).Contains($"ext.{field.Key}")) is { } setter)
                {
                    return MetadataError.Conflict(prefix + "fieldKey", $"Set-fields rule '{setter.RuleKey}' already sets '{field.Key}'; a field can't be both calculated and set by a rule.");
                }

                return kind == RuleKind.AllowedOptions ? ValidateAllowedOptions(field, spec.AllowedOptions, prefix) : null;
        }
    }

    private static MetadataError? ValidateAssignments(ResolvedType resolved, JsonObject? assignments, IReadOnlyList<RuleDefinition> inScope, string prefix)
    {
        if (assignments is null || assignments.Count == 0 || assignments.Count > MaxAssignments)
        {
            return MetadataError.Invalid(prefix + "assignments", $"Set-fields rules need between 1 and {MaxAssignments} assignments.");
        }

        foreach (var (path, _) in assignments)
        {
            var settable = path.StartsWith("ext.", StringComparison.Ordinal)
                ? resolved.Fields.Any(f => $"ext.{f.Key}" == path)
                : CoreFields.TryGetSettable(resolved.Type.Family, path, out _);
            if (!settable)
            {
                var core = string.Join(", ", CoreFields.SettableBy(resolved.Type.Family).Select(f => f.Path));
                return MetadataError.Invalid(prefix + "assignments", $"'{path}' can't be set by a rule. Use ext.<field> or one of: {(core.Length == 0 ? "(none)" : core)}.");
            }

            if (inScope.FirstOrDefault(r => r.Kind == RuleKind.Calculated && $"ext.{r.FieldKey}" == path) is { } calculated)
            {
                return MetadataError.Conflict(prefix + "assignments", $"'{path}' is calculated by rule '{calculated.RuleKey}', so a rule can't set it.");
            }
        }

        return null;
    }

    private static MetadataError? ValidateAllowedOptions(FieldDefinition field, IReadOnlyList<string> options, string prefix)
    {
        if (field.FieldType is not (FieldType.Choice or FieldType.MultiChoice))
        {
            return MetadataError.Invalid(prefix + "fieldKey", "Allowed-options rules apply to choice fields only.");
        }

        if (options.Count == 0 || options.Distinct(StringComparer.Ordinal).Count() != options.Count)
        {
            return MetadataError.Invalid(prefix + "allowedOptions", "List at least one option, each once.");
        }

        var unknown = options.Where(o => !field.Options.Contains(o, StringComparer.Ordinal)).ToList();
        return unknown.Count == 0
            ? null
            : MetadataError.Invalid(prefix + "allowedOptions", $"Not options of '{field.Key}': {string.Join(", ", unknown)}.");
    }

    /// <summary>Effective rules of the type and every descendant, except the rule being defined.</summary>
    private static List<RuleDefinition> RulesInScope(TypeHierarchy hierarchy, string typeKey, string excludingRuleKey) =>
        [.. hierarchy.SelfAndDescendants(typeKey)
            .SelectMany(k => hierarchy.TryResolve(k, out var r) ? r.Rules : [])
            .Where(r => r.RuleKey != excludingRuleKey)];

    private static IEnumerable<string> Targets(RuleDefinition rule) => rule.Assignments?.Select(a => a.Key) ?? [];

    private static (string Field, string Message)? Disallowed(bool present, string field, string message) => present ? (field, message) : null;

    /// <summary>The definition fields shared by add and update requests.</summary>
    private sealed record RuleSpec(
        JsonObject? Condition,
        string? Message,
        string? FieldKey,
        int Priority,
        bool IsDisabled,
        JsonNode? Value,
        JsonObject? Assignments,
        IReadOnlyList<string> AllowedOptions)
    {
        public static RuleSpec From(AddRuleRequest r) =>
            new(r.Condition, NullIfBlank(r.Message), r.FieldKey, r.Priority, r.IsDisabled, r.Value, r.Assignments, r.AllowedOptions ?? []);

        public static RuleSpec From(UpdateRuleRequest r) =>
            new(r.Condition, NullIfBlank(r.Message), r.FieldKey, r.Priority, r.IsDisabled, r.Value, r.Assignments, r.AllowedOptions ?? []);

        public void ApplyTo(RuleDefinition rule)
        {
            rule.Condition = (JsonObject?)Condition?.DeepClone();
            rule.Message = Message;
            rule.FieldKey = FieldKey;
            rule.Priority = Priority;
            rule.IsDisabled = IsDisabled;
            rule.Value = Value?.DeepClone();
            rule.Assignments = (JsonObject?)Assignments?.DeepClone();
            rule.AllowedOptions = [.. AllowedOptions];
        }

        private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private (string Field, string Message)? ValidateCondition(JsonNode? condition, string field)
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

    [LoggerMessage(EventId = 3202, Level = LogLevel.Information, Message = "Added {Kind} rule {RuleKey} to type {TypeKey} (overrides inherited: {Overrides}, disabled: {Disabled})")]
    private static partial void LogRuleAdded(ILogger logger, string ruleKey, RuleKind kind, string typeKey, bool overrides, bool disabled);

    [LoggerMessage(EventId = 3203, Level = LogLevel.Information, Message = "Updated rule {RuleKey} on type {TypeKey}")]
    private static partial void LogRuleUpdated(ILogger logger, string ruleKey, string typeKey);

    [LoggerMessage(EventId = 3204, Level = LogLevel.Information, Message = "Deleted rule {RuleKey} from type {TypeKey}")]
    private static partial void LogRuleDeleted(ILogger logger, string ruleKey, string typeKey);

    [LoggerMessage(EventId = 3205, Level = LogLevel.Information, Message = "Concurrency conflict on rule {RuleKey} of type {TypeKey}")]
    private static partial void LogRuleConflict(ILogger logger, string ruleKey, string typeKey);

    [LoggerMessage(EventId = 3207, Level = LogLevel.Warning, Message = "Type {TypeKey} has configuration warning {Code} on field {FieldKey} (rule {RuleKey})")]
    private static partial void LogTypeWarning(ILogger logger, string typeKey, string code, string? fieldKey, string? ruleKey);

    [LoggerMessage(EventId = 3206, Level = LogLevel.Debug, Message = "Dry run of rules on type {TypeKey} with draft rule {DraftRuleKey}")]
    private static partial void LogDryRun(ILogger logger, string typeKey, string? draftRuleKey);
}
