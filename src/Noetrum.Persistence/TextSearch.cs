using System.Linq.Expressions;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using NpgsqlTypes;

namespace Noetrum.Persistence;

/// <param name="Wanted">Search text for the words it wants; null for none.</param>
/// <param name="Unwanted">Search text that matches any of the words it excludes; null for none.</param>
/// <param name="UnwantedWords">The excluded words by themselves, without the quoted ones, for what isn't in the text (an item's number).</param>
public sealed record SearchAlternative(string? Wanted, string? Unwanted, IReadOnlyList<string> UnwantedWords);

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

        // CONTAINS can't say "without these words" by itself, but the query around it can.
        return (ToContains(text), ToContainsUnwanted(text)) switch
        {
            ({ } condition, null) => rows.Where(r => EF.Functions.Contains(EF.Property<string>(r, Column), condition, Neutral)),
            (null, { } unwanted) => rows.Where(r => !EF.Functions.Contains(EF.Property<string>(r, Column), unwanted, Neutral)),
            ({ } condition, { } unwanted) => rows.Where(r =>
                EF.Functions.Contains(EF.Property<string>(r, Column), condition, Neutral) || !EF.Functions.Contains(EF.Property<string>(r, Column), unwanted, Neutral)),
            _ => rows.Where(_ => false),
        };
    }

    /// <summary>
    /// The search's alternatives (what <c>or</c> separates). For searching records whose text is in several rows, where a row without an
    /// excluded word doesn't mean the record is without it.
    /// </summary>
    public static IReadOnlyList<SearchAlternative> Alternatives(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return [.. Parse(text).Select(a => new SearchAlternative(
            Join(a.Wanted, " "), Join(a.Unwanted, " or "), [.. a.Unwanted.Where(t => !t.IsQuoted).Select(t => t.Text)]))];

        static string? Join(List<Term> terms, string separator) =>
            terms.Count == 0 ? null : string.Join(separator, terms.Select(t => t.IsQuoted || separator != " " ? $"\"{t.Text}\"" : t.Text));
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
    /// The alternatives that want words, as a condition for SQL Server's <c>CONTAINS</c>; null when there are none. For those that
    /// only say what to leave out, which <c>CONTAINS</c> can't express, see <see cref="ToContainsUnwanted"/>.
    /// </summary>
    internal static string? ToContains(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var alternatives = Parse(text).Where(a => a.Wanted.Count > 0)
            .Select(a => $"({string.Join(" AND ", a.Wanted.Select(Quoted))}{string.Concat(a.Unwanted.Select(u => $" AND NOT {Quoted(u)}"))})")
            .ToList();
        return alternatives.Count == 0 ? null : string.Join(" OR ", alternatives);
    }

    /// <summary>
    /// What a row must not match to be found by an alternative that only excludes words; null when there is no such alternative.
    /// With several of them, one is enough, so only a row that has words excluded by each is left out.
    /// </summary>
    internal static string? ToContainsUnwanted(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var alternatives = Parse(text).Where(a => a.Wanted.Count == 0).Select(a => $"({string.Join(" OR ", a.Unwanted.Select(Quoted))})").ToList();
        return alternatives.Count == 0 ? null : string.Join(" AND ", alternatives);
    }

    private sealed record Term(string Text, bool IsQuoted, bool IsNegated);

    /// <summary>Only letters and digits get into the condition, so nothing in the text acts as an operator.</summary>
    private static string Quoted(Term term) => $"\"{Words(term.Text)}\"";

    /// <summary>The words of each alternative. Terms without a letter or digit are left out, and so are alternatives without terms.</summary>
    private static List<(List<Term> Wanted, List<Term> Unwanted)> Parse(string text)
    {
        var alternatives = new List<(List<Term> Wanted, List<Term> Unwanted)> { ([], []) };
        foreach (var term in Terms(text))
        {
            if (!term.IsQuoted && !term.IsNegated && term.Text.Equals("or", StringComparison.OrdinalIgnoreCase))
            {
                alternatives.Add(([], []));
            }
            else if (Words(term.Text).Length > 0)
            {
                (term.IsNegated ? alternatives[^1].Unwanted : alternatives[^1].Wanted).Add(term);
            }
        }

        return [.. alternatives.Where(a => a.Wanted.Count + a.Unwanted.Count > 0)];
    }

    private static IEnumerable<Term> Terms(string text)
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

            yield return new Term(text[start..i], isQuoted, isNegated);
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
