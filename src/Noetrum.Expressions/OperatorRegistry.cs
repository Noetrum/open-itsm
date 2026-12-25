namespace Noetrum.Expressions;

/// <summary>
/// Builds a <see cref="JsonLogicEvaluator"/>. Modules add domain operators (e.g. <c>inGroup</c>)
/// here; any operator added must also be implemented in the TypeScript evaluator and covered by
/// shared vectors if it is used in form rules.
/// </summary>
public sealed class OperatorRegistry
{
    private readonly Dictionary<string, JsonLogicOperator> _operators = new(StringComparer.Ordinal);

    public OperatorRegistry Add(string name, JsonLogicOperator op)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(op);

        if (!_operators.TryAdd(name, op))
        {
            throw new InvalidOperationException($"Operator '{name}' is already registered.");
        }

        return this;
    }

    public JsonLogicEvaluator Build() => new(_operators);
}
