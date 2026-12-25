using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Rules;
using Noetrum.Modules.Metadata.Validation;

namespace Noetrum.Modules.Metadata.Tests;

/// <summary>
/// Runs the language-neutral cases in <c>spec/rules</c>. The web app's TypeScript rule engine runs the
/// same files, so what a form shows matches what the server enforces.
/// </summary>
public sealed class RuleVectorTests
{
    private static readonly JsonLogicEvaluator Evaluator = JsonLogicEvaluator.CreateDefault();

    private static readonly RuleEngine Engine = new(
        Evaluator,
        new RecordValidator(Evaluator, NullLogger<RecordValidator>.Instance),
        NullLogger<RuleEngine>.Instance);

    private static readonly Lazy<IReadOnlyDictionary<string, JsonObject>> Vectors = new(LoadVectors);

    public static TheoryData<string> VectorIds => [.. Vectors.Value.Keys];

    [Fact]
    public void Vectors_are_found()
    {
        Assert.NotEmpty(Vectors.Value);
    }

    [Theory]
    [MemberData(nameof(VectorIds))]
    public void Engine_matches_vector(string id)
    {
        var vector = Vectors.Value[id];
        var expected = vector["expected"]!.AsObject();
        var type = BuildType(vector);
        var previous = vector["previous"]?.AsObject();

        var prepared = Engine.Prepare(type, vector["record"]!.AsObject(), previous);
        var form = Engine.EvaluateForm(type, prepared.Record, previous);

        Assert.True(JsonNode.DeepEquals(expected["record"], prepared.Record), $"record: expected {expected["record"]!.ToJsonString()} but got {prepared.Record.ToJsonString()}");
        Assert.Equal(
            expected["errors"]!.AsArray().Select(e => (e!["path"]!.GetValue<string>(), e["code"]!.GetValue<string>(), e["ruleKey"]?.GetValue<string>())).Order(),
            prepared.Errors.Select(e => (e.Path, e.Code, e.RuleKey)).Order());
        Assert.Equal(expected["applied"]!.AsArray().Select(a => a!.GetValue<string>()), prepared.AppliedRules.Select(a => $"{a.RuleKey}:{a.Path}"));

        var expectedForm = expected["form"]!.AsObject();
        Assert.Equal(Strings(expectedForm["required"]), form.Required.Order(StringComparer.Ordinal));
        Assert.Equal(Strings(expectedForm["readOnly"]), form.ReadOnly.Order(StringComparer.Ordinal));
        Assert.Equal(Strings(expectedForm["hidden"]), form.Hidden.Order(StringComparer.Ordinal));
        Assert.Equal(
            expectedForm["allowedOptions"]!.AsObject().ToDictionary(p => p.Key, p => Strings(p.Value)),
            form.AllowedOptions.ToDictionary(p => p.Key, p => p.Value.ToList()));
    }

    private static List<string> Strings(JsonNode? node) => [.. node!.AsArray().Select(n => n!.GetValue<string>())];

    private static ResolvedType BuildType(JsonObject vector)
    {
        var fields = vector["fields"]!.AsArray().Select(f =>
        {
            var field = new FieldDefinition(Guid.NewGuid(), CoreTypes.Incident, f!["key"]!.GetValue<string>(), f["key"]!.GetValue<string>(),
                Enum.Parse<FieldType>(f["type"]!.GetValue<string>()))
            {
                Options = f["options"] is JsonArray options ? Strings(options) : [],
                IsRequired = f["isRequired"]?.GetValue<bool>() ?? false,
                RequiredWhen = f["requiredWhen"]?.DeepClone().AsObject(),
            };
            return field;
        });

        var rules = vector["rules"]!.AsArray().Select(r => new RuleDefinition(Guid.NewGuid(), CoreTypes.Incident, r!["ruleKey"]!.GetValue<string>(), Enum.Parse<RuleKind>(r["kind"]!.GetValue<string>()))
        {
            Condition = r["condition"]?.DeepClone().AsObject(),
            Message = r["message"]?.GetValue<string>(),
            FieldKey = r["fieldKey"]?.GetValue<string>(),
            Value = r["value"]?.DeepClone(),
            Assignments = r["assignments"]?.DeepClone().AsObject(),
            AllowedOptions = r["allowedOptions"] is JsonArray allowed ? Strings(allowed) : [],
            Priority = r["priority"]?.GetValue<int>() ?? 0,
        });

        var hierarchy = new TypeHierarchy([], fields, rules);
        hierarchy.TryResolve(CoreTypes.Incident, out var type);
        return type;
    }

    private static Dictionary<string, JsonObject> LoadVectors()
    {
        var vectors = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "rule-vectors"), "*.json").Order(StringComparer.Ordinal))
        {
            foreach (var item in JsonNode.Parse(File.ReadAllText(file))!.AsArray())
            {
                vectors.Add($"{Path.GetFileNameWithoutExtension(file)}: {item!["description"]!.GetValue<string>()}", item.AsObject());
            }
        }

        return vectors;
    }
}
