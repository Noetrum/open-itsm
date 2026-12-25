using System.Text.Json.Nodes;

namespace Noetrum.Expressions;

/// <summary>
/// Implements one JSON Logic operator. <paramref name="args"/> are <em>unevaluated</em> so that
/// operators such as <c>if</c>, <c>and</c> and <c>map</c> can evaluate lazily; call
/// <see cref="JsonLogicEvaluator.Evaluate"/> on the arguments you need.
/// </summary>
public delegate JsonNode? JsonLogicOperator(JsonLogicEvaluator evaluator, IReadOnlyList<JsonNode?> args, EvaluationContext context);
