using System.Linq.Expressions;

namespace Noetrum.Expressions.Queries;

/// <summary>
/// Maps JSON Logic <c>var</c> paths to members of <typeparamref name="T"/> so rules can be
/// translated into LINQ predicates (and from there into SQL by EF Core).
/// </summary>
public sealed class FieldMap<T>
{
    private readonly Dictionary<string, LambdaExpression> _fields = new(StringComparer.Ordinal);
    private readonly List<Func<ParameterExpression, string, Expression?>> _fallbacks = [];

    public FieldMap<T> Map<TValue>(string path, Expression<Func<T, TValue>> accessor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(accessor);
        _fields[path] = accessor;
        return this;
    }

    /// <summary>
    /// Adds a resolver for paths that are not mapped explicitly, e.g. provider-specific access to
    /// JSONB extension fields (<c>ext.*</c>). Return <c>null</c> to decline the path.
    /// </summary>
    public FieldMap<T> MapFallback(Func<ParameterExpression, string, Expression?> resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _fallbacks.Add(resolver);
        return this;
    }

    internal Expression? Resolve(ParameterExpression row, string path)
    {
        if (_fields.TryGetValue(path, out var accessor))
        {
            return new ParameterReplacer(accessor.Parameters[0], row).Visit(accessor.Body);
        }

        foreach (var fallback in _fallbacks)
        {
            if (fallback(row, path) is { } resolved)
            {
                return resolved;
            }
        }

        return null;
    }

    private sealed class ParameterReplacer(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
