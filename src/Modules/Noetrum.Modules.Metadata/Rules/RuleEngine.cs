using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Validation;

namespace Noetrum.Modules.Metadata.Rules;

/// <summary>Live state of a record's extension fields, as a form should present them.</summary>
/// <param name="Required">Field keys that must have a value.</param>
/// <param name="ReadOnly">Field keys callers can't change (read-only rules and calculated fields).</param>
/// <param name="Hidden">Field keys a form should hide. A presentation hint only; the server ignores it.</param>
/// <param name="AllowedOptions">For choice fields restricted by a rule: the options currently accepted.</param>
public sealed record FormState(
    IReadOnlySet<string> Required,
    IReadOnlySet<string> ReadOnly,
    IReadOnlySet<string> Hidden,
    IReadOnlyDictionary<string, IReadOnlyList<string>> AllowedOptions);

/// <summary>
/// Runs a type's rules over a record about to be saved. The order is fixed so outcomes are predictable:
/// <list type="number">
/// <item>read-only check: callers may not change fields that were read-only when they loaded the record;</item>
/// <item>defaults (create only) fill empty fields;</item>
/// <item>calculated fields are computed, so before-save rules can use them;</item>
/// <item>before-save <see cref="RuleKind.SetFields"/> rules run once each, in priority order;</item>
/// <item>calculated fields are computed again from the final inputs (they always win);</item>
/// <item>field types, required, validation rules and allowed options are checked on the result.</item>
/// </list>
/// Each rule runs at most once per save, so rules can't loop. A condition or value that can't be
/// evaluated fails closed: the save is rejected with a <c>rule_error</c> naming the rule.
/// </summary>
public sealed partial class RuleEngine(JsonLogicEvaluator evaluator, RecordValidator validator, ILogger<RuleEngine> logger)
{
    /// <param name="record">The record as the caller wants it saved: core fields at the root, extension fields under <c>ext</c>.</param>
    /// <param name="previous">The stored record before this save; <c>null</c> on create.</param>
    public PreparedRecord Prepare(ResolvedType type, JsonObject record, JsonObject? previous)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(record);

        var run = new Run(type, record.DeepClone().AsObject(), previous);
        if (run.Record["ext"] is not (null or JsonObject))
        {
            // The validator reports the malformed extension data; rules can't run without it.
            return new PreparedRecord(run.Record, validator.Validate(type, run.Record, previous), []);
        }

        run.Record["ext"] ??= new JsonObject();

        CheckReadOnly(run);
        if (previous is null)
        {
            ApplyDefaults(run);
        }

        ApplyCalculated(run);
        ApplySetFields(run);
        ApplyCalculated(run);

        run.Errors.AddRange(validator.Validate(type, run.Record, previous));
        CheckAllowedOptions(run);

        return new PreparedRecord(run.Record, Attribute(run), run.Applied);
    }

    public FormState EvaluateForm(ResolvedType type, JsonObject record, JsonObject? previous)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(record);

        var context = new EvaluationContext(record, previous);
        var required = type.Fields.Where(f => validator.IsRequired(f, context)).Select(f => f.Key).ToHashSet(StringComparer.Ordinal);

        var readOnly = ReadOnlyFields(type, context);
        foreach (var rule in Effective(type, RuleKind.Calculated))
        {
            if (Holds(rule, context, valueOnError: true))
            {
                readOnly.Add(rule.FieldKey!);
            }
        }

        // A field with visibility rules is shown while any of them holds. Errors show the field:
        // hiding is cosmetic, and hiding a required field would leave the user stuck.
        var hidden = Effective(type, RuleKind.Visible)
            .GroupBy(r => r.FieldKey!, StringComparer.Ordinal)
            .Where(g => !g.Any(r => Holds(r, context, valueOnError: true)))
            .Select(g => g.Key)
            .ToHashSet(StringComparer.Ordinal);

        return new FormState(required, readOnly, hidden, AllowedOptions(type, context));
    }

    private void CheckReadOnly(Run run)
    {
        // Judge against the state the caller loaded (on create, the record they submitted).
        var seen = run.Previous ?? run.Record;
        var readOnly = ReadOnlyFields(run.Type, new EvaluationContext(seen, null));
        var ext = (JsonObject)run.Record["ext"]!;
        var before = run.Previous?["ext"] as JsonObject;

        foreach (var key in readOnly.Order(StringComparer.Ordinal))
        {
            var changed = run.Previous is null ? !RecordValidator.IsEmpty(ext[key]) : !JsonNode.DeepEquals(ext[key], before?[key]);
            if (changed)
            {
                var label = run.Type.Fields.FirstOrDefault(f => f.Key == key)?.Label ?? key;
                run.Errors.Add(new FieldError($"ext.{key}", "read_only", $"{label} can't be changed."));
            }
        }
    }

    private void ApplyDefaults(Run run)
    {
        var ext = (JsonObject)run.Record["ext"]!;
        foreach (var rule in Effective(run.Type, RuleKind.Default))
        {
            if (RecordValidator.IsEmpty(ext[rule.FieldKey!]) && TryHolds(run, rule, $"ext.{rule.FieldKey}") is true
                && TryEvaluate(run, rule, rule.Value, $"ext.{rule.FieldKey}", out var value))
            {
                Set(run, rule, $"ext.{rule.FieldKey}", value);
            }
        }
    }

    private void ApplyCalculated(Run run)
    {
        foreach (var rule in Effective(run.Type, RuleKind.Calculated))
        {
            var path = $"ext.{rule.FieldKey}";
            if (TryHolds(run, rule, path) is true && TryEvaluate(run, rule, rule.Value, path, out var value))
            {
                Set(run, rule, path, value);
            }
        }
    }

    private void ApplySetFields(Run run)
    {
        foreach (var rule in Effective(run.Type, RuleKind.SetFields))
        {
            if (TryHolds(run, rule, string.Empty) is not true)
            {
                continue;
            }

            // Every value sees the record as it was before this rule, so assignment order doesn't matter.
            var values = new List<(string Path, JsonNode? Value)>();
            foreach (var (path, expression) in rule.Assignments ?? [])
            {
                // Such a rule can't be saved any more, but one saved before that was refused may still be stored.
                if (run.Type.CoreFields.Any(f => f.Path == path && !f.IsSettableByRules))
                {
                    LogAssignmentIgnored(logger, rule.RuleKey, rule.TypeKey, path);
                    continue;
                }

                if (!TryEvaluate(run, rule, expression, path, out var value))
                {
                    values = null;
                    break;
                }

                values.Add((path, value));
            }

            foreach (var (path, value) in values ?? [])
            {
                Set(run, rule, path, value);
            }
        }
    }

    private void CheckAllowedOptions(Run run)
    {
        var allowed = AllowedOptions(run.Type, new EvaluationContext(run.Record, run.Previous));
        var ext = (JsonObject)run.Record["ext"]!;
        foreach (var (key, options) in allowed)
        {
            var selected = ext[key] switch
            {
                JsonArray items => items.Select(i => i?.ToString()),
                JsonValue single when !RecordValidator.IsEmpty(single) => [single.ToString()],
                _ => [],
            };

            if (selected.Any(s => s is null || !options.Contains(s, StringComparer.Ordinal)))
            {
                var label = run.Type.Fields.FirstOrDefault(f => f.Key == key)?.Label ?? key;
                run.Errors.Add(new FieldError($"ext.{key}", "option_not_allowed",
                    options.Count == 0 ? $"{label} has no allowed options right now." : $"{label} must be one of: {string.Join(", ", options)}."));
            }
        }
    }

    private HashSet<string> ReadOnlyFields(ResolvedType type, EvaluationContext context) =>
        Effective(type, RuleKind.ReadOnly)
            .Where(r => Holds(r, context, valueOnError: true))
            .Select(r => r.FieldKey!)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>The first applicable rule (by priority) decides each field's options. Errors allow nothing.</summary>
    private Dictionary<string, IReadOnlyList<string>> AllowedOptions(ResolvedType type, EvaluationContext context)
    {
        var allowed = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var rule in Effective(type, RuleKind.AllowedOptions))
        {
            if (allowed.ContainsKey(rule.FieldKey!))
            {
                continue;
            }

            try
            {
                if (rule.Condition is null || evaluator.IsTruthy(rule.Condition, context))
                {
                    allowed[rule.FieldKey!] = rule.AllowedOptions;
                }
            }
            catch (JsonLogicException ex)
            {
                LogRuleFailed(logger, ex, rule.RuleKey, rule.TypeKey);
                allowed[rule.FieldKey!] = [];
            }
        }

        return allowed;
    }

    private bool Holds(RuleDefinition rule, EvaluationContext context, bool valueOnError)
    {
        try
        {
            return rule.Condition is null || evaluator.IsTruthy(rule.Condition, context);
        }
        catch (JsonLogicException ex)
        {
            LogRuleFailed(logger, ex, rule.RuleKey, rule.TypeKey);
            return valueOnError;
        }
    }

    /// <summary>Evaluates a rule's condition during a save; on error records a <c>rule_error</c> and returns <c>null</c>.</summary>
    private bool? TryHolds(Run run, RuleDefinition rule, string path)
    {
        try
        {
            return rule.Condition is null || evaluator.IsTruthy(rule.Condition, run.Context);
        }
        catch (JsonLogicException ex)
        {
            Failed(run, rule, path, ex);
            return null;
        }
    }

    private bool TryEvaluate(Run run, RuleDefinition rule, JsonNode? expression, string path, out JsonNode? value)
    {
        try
        {
            value = evaluator.Evaluate(expression, run.Context);
            return true;
        }
        catch (JsonLogicException ex)
        {
            Failed(run, rule, path, ex);
            value = null;
            return false;
        }
    }

    private void Failed(Run run, RuleDefinition rule, string path, JsonLogicException exception)
    {
        LogRuleFailed(logger, exception, rule.RuleKey, rule.TypeKey);
        run.Errors.Add(new FieldError(path, "rule_error", $"Rule '{rule.RuleKey}' could not be evaluated, so the record can't be saved. Ask an administrator to fix the rule.", rule.RuleKey));
    }

    private void Set(Run run, RuleDefinition rule, string path, JsonNode? value)
    {
        var (parent, key) = Locate(run.Record, path);
        var old = parent[key];
        if (value is null && path.StartsWith("ext.", StringComparison.Ordinal))
        {
            // An empty extension field is absent, matching how callers clear one.
            if (old is null)
            {
                return;
            }

            parent.Remove(key);
        }
        else
        {
            if (JsonNode.DeepEquals(old, value))
            {
                return;
            }

            parent[key] = value?.DeepClone();
        }

        run.Applied.Add(new RuleApplication(rule.RuleKey, path, old?.DeepClone(), value?.DeepClone()));
        run.SetBy[path] = rule.RuleKey;
        LogRuleApplied(logger, rule.RuleKey, path);
    }

    private static (JsonObject Parent, string Key) Locate(JsonObject record, string path) =>
        path.StartsWith("ext.", StringComparison.Ordinal) ? ((JsonObject)record["ext"]!, path[4..]) : (record, path);

    /// <summary>
    /// Errors on a value a rule produced name that rule, so the user knows they didn't cause it. A rule
    /// that fails in both calculation passes is reported once.
    /// </summary>
    private static List<FieldError> Attribute(Run run) =>
        [.. run.Errors
            .Select(e => e.RuleKey is null && run.SetBy.TryGetValue(e.Path, out var ruleKey)
                ? e with { RuleKey = ruleKey, Message = $"{e.Message} (set by rule '{ruleKey}')" }
                : e)
            .DistinctBy(e => (e.Path, e.Code, e.RuleKey))];

    private static IEnumerable<RuleDefinition> Effective(ResolvedType type, RuleKind kind) => type.Rules.Where(r => r.Kind == kind);

    private sealed class Run(ResolvedType type, JsonObject record, JsonObject? previous)
    {
        public ResolvedType Type { get; } = type;

        public JsonObject Record { get; } = record;

        public JsonObject? Previous { get; } = previous;

        // Holds a reference to Record, so evaluations see every change made earlier in the run.
        public EvaluationContext Context { get; } = new(record, previous);

        public List<FieldError> Errors { get; } = [];

        public List<RuleApplication> Applied { get; } = [];

        public Dictionary<string, string> SetBy { get; } = new(StringComparer.Ordinal);
    }

    [LoggerMessage(EventId = 3010, Level = LogLevel.Error, Message = "Rule {RuleKey} on type {TypeKey} failed to evaluate")]
    private static partial void LogRuleFailed(ILogger logger, Exception exception, string ruleKey, string typeKey);

    [LoggerMessage(EventId = 3011, Level = LogLevel.Debug, Message = "Rule {RuleKey} set {Path}")]
    private static partial void LogRuleApplied(ILogger logger, string ruleKey, string path);

    [LoggerMessage(EventId = 3012, Level = LogLevel.Warning, Message = "Ignored rule {RuleKey} on type {TypeKey} setting {Path}, which rules may not set; remove it from the rule")]
    private static partial void LogAssignmentIgnored(ILogger logger, string ruleKey, string typeKey, string path);
}
