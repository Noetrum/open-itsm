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
    private readonly Dictionary<string, JsonDocumentAccess<T>> _documents = new(StringComparer.Ordinal);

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

    /// <summary>
    /// Makes every key of a JSON document queryable as <c>prefix.key</c>. Values have the type the document gives them,
    /// so a comparison with a value of another type doesn't match instead of being an error.
    /// </summary>
    /// <param name="matches">Whether a SQL/JSON path finds anything in the row's document, given its variables as a JSON object.</param>
    /// <param name="time">The document's value under a key as a time, or <c>null</c> when it isn't one.</param>
    public FieldMap<T> MapDocument(string prefix, Expression<Func<T, string, string, bool>> matches, Expression<Func<T, string, DateTimeOffset?>> time)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        ArgumentNullException.ThrowIfNull(matches);
        ArgumentNullException.ThrowIfNull(time);
        _documents[prefix] = new JsonDocumentAccess<T>(matches, time);
        return this;
    }

    /// <summary>The document a path points into and the key within it, or <c>null</c> for any other path.</summary>
    internal (JsonDocumentAccess<T> Document, string Key)? ResolveDocument(string path)
    {
        var dot = path.IndexOf('.', StringComparison.Ordinal);
        return dot > 0 && _documents.TryGetValue(path[..dot], out var document) && JsonDocumentAccess.IsKey(path[(dot + 1)..])
            ? (document, path[(dot + 1)..])
            : null;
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
}

internal sealed class ParameterReplacer(ParameterExpression from, Expression to) : ExpressionVisitor
{
    protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
}
