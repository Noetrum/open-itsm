using System.Text.Json.Nodes;
using Noetrum.Expressions.Operators;

namespace Noetrum.Expressions.Tests;

public sealed class JsonLogicEvaluatorTests
{
    private static readonly JsonLogicEvaluator Evaluator = JsonLogicEvaluator.CreateDefault();

    [Fact]
    public void Unknown_operator_throws()
    {
        var rule = JsonNode.Parse("""{"nope": [1]}""");

        var ex = Assert.Throws<JsonLogicException>(() => Evaluator.Evaluate(rule, new EvaluationContext(null)));

        Assert.Contains("nope", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FindUnknownOperators_reports_nested_unknowns_once()
    {
        var rule = JsonNode.Parse("""{"and": [{"inGroup": ["x", "y"]}, {"or": [{"inGroup": []}, {"bogus": 1}]}, {"==": [1, 1]}]}""");

        var unknown = Evaluator.FindUnknownOperators(rule);

        Assert.Equal(["bogus", "inGroup"], unknown);
    }

    [Fact]
    public void Custom_operator_can_be_registered()
    {
        var evaluator = new OperatorRegistry()
            .AddStandard()
            .Add("double", (e, args, c) => JsonValue.Create(JsonSemantics.ToNumber(e.Evaluate(args[0], c)) * 2))
            .Build();

        var result = evaluator.Evaluate(JsonNode.Parse("""{"double": {"var": "n"}}"""), new EvaluationContext(JsonNode.Parse("""{"n": 21}""")));

        Assert.Equal(42d, result!.GetValue<double>());
    }

    [Fact]
    public void Registering_duplicate_operator_throws()
    {
        var registry = new OperatorRegistry().AddStandard();

        Assert.Throws<InvalidOperationException>(() => registry.Add("var", (_, _, _) => null));
    }

    [Fact]
    public void Evaluation_does_not_mutate_input_data()
    {
        var data = JsonNode.Parse("""{"xs": [1, 2], "a": {"b": 1}}""");
        var before = data!.ToJsonString();
        var rule = JsonNode.Parse("""{"merge": [{"var": "xs"}, [{"var": "a"}], {"filter": [{"var": "xs"}, true]}]}""");

        Evaluator.Evaluate(rule, new EvaluationContext(data));

        Assert.Equal(before, data.ToJsonString());
    }

    [Fact]
    public void IsTruthy_follows_json_logic_rules()
    {
        Assert.False(Evaluator.IsTruthy(JsonNode.Parse("[]"), new EvaluationContext(null)));
        Assert.True(Evaluator.IsTruthy(JsonNode.Parse("\"0\""), new EvaluationContext(null)));
    }
}
