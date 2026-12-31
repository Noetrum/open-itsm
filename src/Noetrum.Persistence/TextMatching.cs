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

    /// <summary>Keeps the rows whose text matches a <c>LIKE</c> pattern, ignoring case. Escape <c>%</c>, <c>_</c>, <c>[</c> and <c>\</c> with <c>\</c>.</summary>
    public static IQueryable<T> WhereLikeIgnoringCase<T>(
        this IQueryable<T> rows, DatabaseFacade database, Expression<Func<T, string?>> text, string pattern)
    {
        ArgumentNullException.ThrowIfNull(text);
        Expression<Func<string, bool>> matches = database.IsSqlServer()
            ? value => EF.Functions.Like(EF.Functions.Collate(value, IgnoreCase), pattern, Escape)
            : value => EF.Functions.ILike(value, pattern, Escape);
        var body = new Replace(matches.Parameters[0], text.Body).Visit(matches.Body);
        return rows.Where(Expression.Lambda<Func<T, bool>>(body, text.Parameters));
    }
}
