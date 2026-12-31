using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Noetrum.Persistence;

public static class TextMatching
{
    /// <summary>What <c>\</c> does in a pattern: takes the character after it literally.</summary>
    private const string Escape = "\\";

    /// <summary>Ignores case but not accents, as PostgreSQL's <c>ILIKE</c> does.</summary>
    private const string IgnoreCase = "Latin1_General_100_CI_AS_KS_WS_SC";

    /// <summary>Makes text match itself in a <c>LIKE</c> pattern. <c>[</c> is only special to SQL Server.</summary>
    public static string EscapeLike(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal)
            .Replace("[", "\\[", StringComparison.Ordinal);
    }

    /// <summary>Keeps the rows where any of the texts contains <paramref name="part"/>, ignoring case.</summary>
    public static IQueryable<T> WhereContainsIgnoringCase<T>(
        this IQueryable<T> rows, DatabaseFacade database, string part, params Expression<Func<T, string?>>[] texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var matches = Matches(database, $"%{EscapeLike(part)}%");
        var row = Expression.Parameter(typeof(T), "row");
        var any = texts.Select(text => In(matches, new Replace(text.Parameters[0], row).Visit(text.Body))).Aggregate(Expression.OrElse);
        return rows.Where(Expression.Lambda<Func<T, bool>>(any, row));
    }

    /// <summary>Keeps the rows whose text matches a <c>LIKE</c> pattern, ignoring case. Put text into it with <see cref="EscapeLike"/>.</summary>
    public static IQueryable<T> WhereLikeIgnoringCase<T>(
        this IQueryable<T> rows, DatabaseFacade database, Expression<Func<T, string?>> text, string pattern)
    {
        ArgumentNullException.ThrowIfNull(text);
        return rows.Where(Expression.Lambda<Func<T, bool>>(In(Matches(database, pattern), text.Body), text.Parameters));
    }

    private static Expression<Func<string, bool>> Matches(DatabaseFacade database, string pattern) =>
        database.IsSqlServer()
            ? value => EF.Functions.Like(EF.Functions.Collate(value, IgnoreCase), pattern, Escape)
            : value => EF.Functions.ILike(value, pattern, Escape);

    private static Expression In(Expression<Func<string, bool>> matches, Expression text) => new Replace(matches.Parameters[0], text).Visit(matches.Body);
}
