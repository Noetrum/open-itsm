using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Rules;
using Noetrum.Modules.Metadata.Validation;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using static Noetrum.Modules.Metadata.Application.MetadataChecks;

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

        var planned = PlanType(request, await registry.GetAsync(cancellationToken));
        if (planned.Value is not { } type)
        {
            return planned.Error!;
        }

        db.Types.Add(type);
        await db.SaveChangesAsync(cancellationToken);
        registry.Invalidate();

        LogTypeCreated(logger, type.Key, type.ParentKey);
        return MetadataResult.Success((await GetTypeAsync(type.Key, cancellationToken))!);
    }

    /// <summary>Validates a new type against <paramref name="hierarchy"/> and builds it, without saving.</summary>
    internal MetadataResult<TypeDefinition> PlanType(CreateTypeRequest request, TypeHierarchy hierarchy)
    {
        if (Invalid(ValidateKey(request.Key, "key"), ValidateText(request.Name, "name", 100, required: true), ValidateText(request.Description, "description", 1000, required: false)) is { } invalid)
        {
            return invalid;
        }

        if (hierarchy.TryGet(request.Key, out _))
        {
            return MetadataError.Conflict("key", $"A type with key '{request.Key}' already exists.");
        }

        if (request.ParentKey is null || !hierarchy.TryGet(request.ParentKey, out var parent))
        {
            return MetadataError.Invalid("parentKey", $"Parent type '{request.ParentKey}' does not exist.");
        }

        return MetadataResult.Success(new TypeDefinition(NewId(), request.Key, request.Name.Trim(), request.Description?.Trim(), parent.Key, parent.Family, request.IsAbstract));
    }

    public async Task<MetadataResult<ResolvedTypeDto>> AddFieldAsync(string typeKey, AddFieldRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var planned = PlanField(typeKey, request, await registry.GetAsync(cancellationToken));
        if (planned.Value is not { } field)
        {
            return planned.Error!;
        }

        db.Fields.Add(field);
        await db.SaveChangesAsync(cancellationToken);
        registry.Invalidate();

        LogFieldAdded(logger, field.Key, typeKey, field.FieldType);
        return MetadataResult.Success(WithWarningsLogged((await GetTypeAsync(typeKey, cancellationToken))!));
    }

    /// <summary>Validates a new field against <paramref name="hierarchy"/> and builds it, without saving.</summary>
    internal MetadataResult<FieldDefinition> PlanField(string typeKey, AddFieldRequest request, TypeHierarchy hierarchy)
    {
        if (!hierarchy.TryResolve(typeKey, out var resolved))
        {
            return MetadataError.NotFound($"Type '{typeKey}' does not exist.");
        }

        if (Invalid([
                ValidateKey(request.Key, "key"),
                ValidateText(request.Label, "label", 100, required: true),
                ValidateText(request.Description, "description", 1000, required: false),
                ValidateFieldShape(request, hierarchy),
                ValidateCondition(request.RequiredWhen, "requiredWhen"),
                .. Translations.Check(request.Translations, request.Options)]) is { } invalid)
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
            ListKey = request.ListKey,
            ReferenceTypeKey = request.ReferenceTypeKey,
            MaxLength = request.MaxLength,
            IsIndexed = request.IsIndexed,
            SortOrder = request.SortOrder,
            Translations = Translations.ToStored(request.Translations),
        };

        return MetadataResult.Success(field);
    }

    /// <summary>An admin-defined type as declared, or <c>null</c> for a built-in or unknown one.</summary>
    public async Task<VersionedType?> GetTypeDefinitionAsync(string key, CancellationToken cancellationToken) =>
        await db.Types.AsNoTracking().SingleOrDefaultAsync(t => t.Key == key, cancellationToken) is { } type
            ? new VersionedType(type.ToDto(), type.Version)
            : null;

    public async Task<MetadataResult<VersionedType>> UpdateTypeAsync(string key, UpdateTypeRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (CoreTypes.TryGet(key, out _) && !await db.Types.AnyAsync(t => t.Key == key, cancellationToken))
        {
            return MetadataError.Conflict("key", $"'{key}' is a built-in type and can't be changed. Derive a type from it instead.");
        }

        var type = await db.Types.SingleOrDefaultAsync(t => t.Key == key, cancellationToken);
        if (type is null)
        {
            return MetadataError.NotFound($"Type '{key}' does not exist.");
        }

        if (CheckIfMatch(ifMatch, type.Version) is { } precondition)
        {
            LogTypeConflict(logger, key);
            return precondition;
        }

        if (ApplyTypeUpdate(type, request) is { } invalid)
        {
            return invalid;
        }

        if (!await TrySaveAsync(cancellationToken))
        {
            LogTypeConflict(logger, key);
            return MetadataError.PreconditionFailed;
        }

        LogTypeUpdated(logger, key);
        return MetadataResult.Success((await GetTypeDefinitionAsync(key, cancellationToken))!);
    }

    /// <summary>Validates new contents for a tracked type and applies them, without saving.</summary>
    internal static MetadataError? ApplyTypeUpdate(TypeDefinition type, UpdateTypeRequest request)
    {
        if (Invalid(
                ValidateText(request.Name, "name", 100, required: true),
                ValidateText(request.Description, "description", 1000, required: false),
                Disallowed(request.IsAbstract && !type.IsAbstract, "isAbstract", "Records of this type may exist, so it can't become a type that only groups others.")) is { } invalid)
        {
            return invalid;
        }

        type.Name = request.Name.Trim();
        type.Description = request.Description?.Trim();
        type.IsAbstract = request.IsAbstract;
        return null;
    }

    /// <summary>A field as declared on a type, or <c>null</c> if that type itself doesn't declare it.</summary>
    public async Task<VersionedField?> GetFieldAsync(string typeKey, string fieldKey, CancellationToken cancellationToken) =>
        await db.Fields.AsNoTracking().SingleOrDefaultAsync(f => f.TypeKey == typeKey && f.Key == fieldKey, cancellationToken) is { } field
            ? new VersionedField(field.ToDto(), field.Version)
            : null;

    public async Task<MetadataResult<VersionedField>> UpdateFieldAsync(string typeKey, string fieldKey, UpdateFieldRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var field = await db.Fields.SingleOrDefaultAsync(f => f.TypeKey == typeKey && f.Key == fieldKey, cancellationToken);
        if (field is null)
        {
            return MetadataError.NotFound($"Field '{fieldKey}' is not defined on '{typeKey}'.");
        }

        if (CheckIfMatch(ifMatch, field.Version) is { } precondition)
        {
            LogFieldConflict(logger, fieldKey, typeKey);
            return precondition;
        }

        if (ApplyFieldUpdate(field, request, await registry.GetAsync(cancellationToken)) is { } invalid)
        {
            return invalid;
        }

        if (!await TrySaveAsync(cancellationToken))
        {
            LogFieldConflict(logger, fieldKey, typeKey);
            return MetadataError.PreconditionFailed;
        }

        LogFieldUpdated(logger, fieldKey, typeKey);
        WithWarningsLogged((await GetTypeAsync(typeKey, cancellationToken))!);
        return MetadataResult.Success((await GetFieldAsync(typeKey, fieldKey, cancellationToken))!);
    }

    /// <summary>
    /// Validates new contents for a tracked field and applies them, without saving. Refuses anything that would make a
    /// value some record already holds invalid: removing an option or shortening the longest text.
    /// </summary>
    internal MetadataError? ApplyFieldUpdate(FieldDefinition field, UpdateFieldRequest request, TypeHierarchy hierarchy)
    {
        var whole = new AddFieldRequest(
            field.Key, request.Label, field.FieldType, request.Description, request.IsRequired, request.RequiredWhen, request.Options, field.ReferenceTypeKey,
            request.MaxLength, request.IsIndexed, request.SortOrder, field.ListKey);
        if (Invalid([
                ValidateText(request.Label, "label", 100, required: true),
                ValidateText(request.Description, "description", 1000, required: false),
                ValidateFieldShape(whole, hierarchy),
                ValidateCondition(request.RequiredWhen, "requiredWhen"),
                .. Translations.Check(request.Translations, request.Options)]) is { } invalid)
        {
            return invalid;
        }

        var removed = field.Options.Except(request.Options ?? [], StringComparer.Ordinal).ToList();
        if (removed.Count > 0)
        {
            return MetadataError.Invalid("options", $"Options can't be removed because records may use them: {string.Join(", ", removed)}.");
        }

        if (RecordValidator.MaxLengthOf(field.FieldType, request.MaxLength) < RecordValidator.MaxLengthOf(field.FieldType, field.MaxLength))
        {
            return MetadataError.Invalid("maxLength", $"Records may hold longer text, so this can't go below {RecordValidator.MaxLengthOf(field.FieldType, field.MaxLength)}.");
        }

        field.Label = request.Label.Trim();
        field.Description = request.Description?.Trim();
        field.IsRequired = request.IsRequired;
        field.RequiredWhen = (JsonObject?)request.RequiredWhen?.DeepClone();
        field.Options = [.. request.Options ?? []];
        field.MaxLength = request.MaxLength;
        field.IsIndexed = request.IsIndexed;
        field.SortOrder = request.SortOrder;
        if (request.Translations is not null)
        {
            field.Translations = Translations.ToStored(request.Translations);
        }

        return null;
    }

    /// <summary>Saves, or returns false when someone else changed the same row since it was read.</summary>
    private async Task<bool> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }

        registry.Invalidate();
        return true;
    }

    public async Task<MetadataResult<ResolvedTypeDto>> AddRuleAsync(string typeKey, AddRuleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var hierarchy = await registry.GetAsync(cancellationToken);
        if (!hierarchy.TryResolve(typeKey, out var resolved))
        {
            return MetadataError.NotFound($"Type '{typeKey}' does not exist.");
        }

        // The cached hierarchy can lag a write from another instance, so the database has the last word.
        if (Invalid(ValidateKey(request.RuleKey, "ruleKey")) is null && await RuleExistsOnTypeAsync(typeKey, request.RuleKey, cancellationToken))
        {
            return RuleExists(typeKey, request.RuleKey);
        }

        var planned = PlanRule(typeKey, request, hierarchy);
        if (planned.Value is not { } rule)
        {
            return planned.Error!;
        }

        db.Rules.Add(rule);
        await db.SaveChangesAsync(cancellationToken);
        registry.Invalidate();

        LogRuleAdded(logger, rule.RuleKey, rule.Kind, typeKey, OverridesInherited(hierarchy, resolved, rule.RuleKey) is not null, rule.IsDisabled);
        return MetadataResult.Success(WithWarningsLogged((await GetTypeAsync(typeKey, cancellationToken))!));
    }

    /// <summary>
    /// Validates a new definition for a tracked rule against <paramref name="hierarchy"/> and applies it, without
    /// saving. As with <see cref="UpdateRuleAsync"/>, its key and kind stay.
    /// </summary>
    internal MetadataError? ApplyRuleUpdate(RuleDefinition rule, AddRuleRequest request, TypeHierarchy hierarchy)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(request);
        if (!hierarchy.TryResolve(rule.TypeKey, out var resolved))
        {
            return MetadataError.NotFound($"Type '{rule.TypeKey}' does not exist.");
        }

        var spec = RuleSpec.From(request);
        if (ValidateRule(hierarchy, resolved, rule.RuleKey, rule.Kind, spec) is { } invalid)
        {
            return invalid;
        }

        spec.ApplyTo(rule);
        return null;
    }

    /// <summary>Validates a new rule against <paramref name="hierarchy"/> and builds it, without saving.</summary>
    internal MetadataResult<RuleDefinition> PlanRule(string typeKey, AddRuleRequest request, TypeHierarchy hierarchy)
    {
        if (!hierarchy.TryResolve(typeKey, out var resolved))
        {
            return MetadataError.NotFound($"Type '{typeKey}' does not exist.");
        }

        if (Invalid(ValidateKey(request.RuleKey, "ruleKey")) is { } badKey)
        {
            return badKey;
        }

        if (hierarchy.DeclaredRules(typeKey).Any(r => r.RuleKey == request.RuleKey))
        {
            return RuleExists(typeKey, request.RuleKey);
        }

        var spec = RuleSpec.From(request);
        if (ValidateRule(hierarchy, resolved, request.RuleKey, request.Kind, spec) is { } invalid)
        {
            return invalid;
        }

        var rule = new RuleDefinition(NewId(), typeKey, request.RuleKey, request.Kind);
        spec.ApplyTo(rule);
        return MetadataResult.Success(rule);
    }

    private static MetadataError RuleExists(string typeKey, string ruleKey) =>
        MetadataError.Conflict("ruleKey", $"Rule '{ruleKey}' is already defined on '{typeKey}'.");

    /// <summary>The rules declared on a type itself, disabled overrides included, or <c>null</c> if there's no such type.</summary>
    public async Task<IReadOnlyList<RuleDefinitionDto>?> ListRulesAsync(string typeKey, CancellationToken cancellationToken)
    {
        if (!(await registry.GetAsync(cancellationToken)).TryGet(typeKey, out _))
        {
            return null;
        }

        var rules = await db.Rules.AsNoTracking()
            .Where(r => r.TypeKey == typeKey)
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.RuleKey)
            .ToListAsync(cancellationToken);
        return [.. rules.Select(r => r.ToDto())];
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

                return kind == RuleKind.AllowedOptions ? ValidateAllowedOptions(resolved, field, spec.AllowedOptions, prefix) : null;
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
                : CoreFields.TryGetSettable(resolved.Type.Family, path, out _) || resolved.CoreFields.Any(f => f.Path == path && f.IsSettableByRules);
            if (!settable)
            {
                var core = string.Join(", ", CoreFields.SettableBy(resolved.Type.Family).Select(f => f.Path).Concat(resolved.CoreFields.Where(f => f.IsSettableByRules).Select(f => f.Path)));
                return MetadataError.Invalid(prefix + "assignments", $"'{path}' can't be set by a rule. Use ext.<field> or one of: {(core.Length == 0 ? "(none)" : core)}.");
            }

            if (inScope.FirstOrDefault(r => r.Kind == RuleKind.Calculated && $"ext.{r.FieldKey}" == path) is { } calculated)
            {
                return MetadataError.Conflict(prefix + "assignments", $"'{path}' is calculated by rule '{calculated.RuleKey}', so a rule can't set it.");
            }
        }

        return null;
    }

    private static MetadataError? ValidateAllowedOptions(ResolvedType resolved, FieldDefinition field, IReadOnlyList<string> options, string prefix)
    {
        if (field.FieldType is not (FieldType.Choice or FieldType.MultiChoice))
        {
            return MetadataError.Invalid(prefix + "fieldKey", "Allowed-options rules apply to choice fields only.");
        }

        if (options.Count == 0 || options.Distinct(StringComparer.Ordinal).Count() != options.Count)
        {
            return MetadataError.Invalid(prefix + "allowedOptions", "List at least one option, each once.");
        }

        var choices = resolved.ChoicesFor(field).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var unknown = options.Where(o => !choices.Contains(o)).ToList();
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

        if (request.ListKey is not null)
        {
            if (!isChoice)
            {
                return ("listKey", "Only choice fields can use a value list.");
            }

            if (options.Count > 0)
            {
                return ("options", "Use either options or listKey, not both.");
            }

            return hierarchy.TryGetList(request.ListKey, out _)
                ? ValidateNonChoiceShape(request, hierarchy)
                : ("listKey", $"Value list '{request.ListKey}' does not exist.");
        }

        if (isChoice)
        {
            if (options.Count == 0 || options.Count > MaxOptions)
            {
                return ("options", $"Choice fields need a listKey or between 1 and {MaxOptions} options.");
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

        return ValidateNonChoiceShape(request, hierarchy);
    }

    private static (string Field, string Message)? ValidateNonChoiceShape(AddFieldRequest request, TypeHierarchy hierarchy)
    {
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

    private Guid NewId() => OrderedIds.Next(timeProvider.GetUtcNow());

    [LoggerMessage(EventId = 3260, Level = LogLevel.Information, Message = "Updated type {TypeKey}")]
    private static partial void LogTypeUpdated(ILogger logger, string typeKey);

    [LoggerMessage(EventId = 3261, Level = LogLevel.Information, Message = "Concurrency conflict on type {TypeKey}")]
    private static partial void LogTypeConflict(ILogger logger, string typeKey);

    [LoggerMessage(EventId = 3262, Level = LogLevel.Information, Message = "Updated field {FieldKey} on type {TypeKey}")]
    private static partial void LogFieldUpdated(ILogger logger, string fieldKey, string typeKey);

    [LoggerMessage(EventId = 3263, Level = LogLevel.Information, Message = "Concurrency conflict on field {FieldKey} of type {TypeKey}")]
    private static partial void LogFieldConflict(ILogger logger, string fieldKey, string typeKey);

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
