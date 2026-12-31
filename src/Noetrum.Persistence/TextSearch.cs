using System.Linq.Expressions;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using NpgsqlTypes;

namespace Noetrum.Persistence;

/// <summary>
/// Full-text search with web search syntax (words, <c>"phrases"</c>, <c>or</c>, <c>-without</c>) over an entity's
/// <see cref="Column"/>. Words aren't stemmed and none are ignored, so it works the same in every language.
/// </summary>
public static class TextSearch
{
    /// <summary>The generated column that's searched: a <c>tsvector</c> on Postgres, the text itself on SQL Server.</summary>
    public const string Column = "SearchVector";

    private const string Postgres = "simple";

    /// <summary>SQL Server's language-neutral word breaker.</summary>
    private const int Neutral = 0;

    /// <summary>
    /// Adds the searched text for SQL Server. A migration has to give the column a full-text index. Words of one search
    /// may be in different fields, which SQL Server only allows for when they're in one column.
    /// </summary>
    public static void HasSqlServerSearchText<T>(this ModelBuilder modelBuilder, string sql)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<T>().Property<string>(Column).HasComputedColumnSql(sql, stored: true);
    }

    public static IQueryable<T> WhereMatches<T>(this IQueryable<T> rows, DatabaseFacade database, string text)
        where T : class
    {
        if (!database.IsSqlServer())
        {
            return rows.Where(r => EF.Property<NpgsqlTsVector>(r, Column).Matches(EF.Functions.WebSearchToTsQuery(Postgres, text)));
        }

        return ToContains(text) is { } condition
            ? rows.Where(r => EF.Functions.Contains(EF.Property<string>(r, Column), condition, Neutral))
            : rows.Where(_ => false);
    }

    /// <summary>
    /// Best matches first. Postgres ranks by the weights in the column; SQL Server puts rows that match in the first of
    /// <paramref name="fields"/> before those that match in the next. Those need full-text indexes as well.
    /// </summary>
    public static IOrderedQueryable<T> OrderByRelevance<T>(
        this IQueryable<T> rows, DatabaseFacade database, string text, params IReadOnlyList<Expression<Func<T, string?>>> fields)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (!database.IsSqlServer())
        {
            return rows.OrderByDescending(r => EF.Property<NpgsqlTsVector>(r, Column).Rank(EF.Functions.WebSearchToTsQuery(Postgres, text)));
        }

        var condition = ToContains(text);
        IOrderedQueryable<T>? ordered = null;
        foreach (var field in fields)
        {
            Expression<Func<string, int>> contains = value => EF.Functions.Contains(value, condition!, Neutral) ? 0 : 1;
            var key = Expression.Lambda<Func<T, int>>(new Replace(contains.Parameters[0], field.Body).Visit(contains.Body), field.Parameters);
            ordered = ordered is null ? (condition is null ? rows.OrderBy(_ => 0) : rows.OrderBy(key)) : condition is null ? ordered : ordered.ThenBy(key);
        }

        return ordered ?? rows.OrderBy(_ => 0);
    }

    /// <summary>
    /// The search as a condition for SQL Server's <c>CONTAINS</c>, or null when it matches nothing. A search that only says
    /// what to leave out matches nothing: <c>CONTAINS</c> can't express it.
    /// </summary>
    internal static string? ToContains(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var alternatives = new List<string>();
        var wanted = new List<string>();
        var unwanted = new List<string>();
        foreach (var (term, isQuoted, isNegated) in Terms(text))
        {
            if (!isQuoted && !isNegated && term.Equals("or", StringComparison.OrdinalIgnoreCase))
            {
                EndAlternative();
                continue;
            }

            // Only letters and digits get into the condition, so nothing in the text acts as an operator.
            if (Words(term) is { Length: > 0 } words)
            {
                (isNegated ? unwanted : wanted).Add($"\"{words}\"");
            }
        }

        EndAlternative();
        return alternatives.Count == 0 ? null : string.Join(" OR ", alternatives);

        void EndAlternative()
        {
            if (wanted.Count > 0)
            {
                alternatives.Add($"({string.Join(" AND ", wanted)}{string.Concat(unwanted.Select(u => $" AND NOT {u}"))})");
            }

            wanted.Clear();
            unwanted.Clear();
        }
    }

    private static IEnumerable<(string Term, bool IsQuoted, bool IsNegated)> Terms(string text)
    {
        var i = 0;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
                continue;
            }

            var isNegated = text[i] == '-';
            i += isNegated ? 1 : 0;
            var isQuoted = i < text.Length && text[i] == '"';
            i += isQuoted ? 1 : 0;
            var start = i;
            while (i < text.Length && (isQuoted ? text[i] != '"' : !char.IsWhiteSpace(text[i]) && text[i] != '"'))
            {
                i++;
            }

            yield return (text[start..i], isQuoted, isNegated);
            i += isQuoted ? 1 : 0;
        }
    }

    private static string Words(string term)
    {
        var words = new StringBuilder();
        foreach (var rune in term.EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune) || Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark)
            {
                words.Append(rune);
            }
            else if (words.Length > 0 && words[^1] != ' ')
            {
                words.Append(' ');
            }
        }

        return words.ToString().Trim();
    }
}
