using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Noetrum.Expressions.Queries;

/// <summary>
/// Search text with conditions on fields among its words: <c>type:incident priority&lt;=2 -status:closed printer</c>.
/// The conditions become JSON Logic, so they can do exactly what a filter can; the other words stay a full-text search.
/// </summary>
/// <remarks>
/// A condition is a known field's name, an operator (<c>:</c>, <c>=</c>, <c>!=</c>, <c>&lt;</c>, <c>&lt;=</c>, <c>&gt;</c>, <c>&gt;=</c>)
/// and a value, without spaces between them. Several values, separated by commas, match any. <c>-</c> in front turns it round.
/// Text that only looks like a condition ("ORA:1234", a web address) names no field, so it's searched for as it is, and
/// quotes make anything plain text.
/// </remarks>
public sealed partial class SearchText
{
    /// <summary>The longest time from today, in days or weeks. It stays far inside the calendar.</summary>
    private const int MaxDays = 36_500;

    /// <summary>The most people and groups a search can name. Each is looked up by itself and can stand for many records.</summary>
    public const int MaxNames = 10;

    private readonly List<Term> _terms;

    private SearchText(List<Term> terms, string words) => (_terms, Words) = (terms, words);

    private sealed record Days(DateOnly Today, TimeZoneInfo Zone);

    private sealed record Value(string Text, bool IsQuoted);

    private sealed record Term(string Name, IReadOnlyList<SearchField> Fields, bool IsNegated, string Operator, IReadOnlyList<Value> Values);

    /// <summary>What's left for full-text search; empty when the text is all conditions.</summary>
    public string Words { get; }

    public bool HasConditions => _terms.Count > 0;

    /// <summary>Names of people the conditions mention, to look up before <see cref="ToFilter"/>.</summary>
    public IReadOnlyList<string> People => [.. NamesOf(SearchFieldKind.Person).Distinct(StringComparer.Ordinal)];

    /// <summary>Names of groups the conditions mention, to look up before <see cref="ToFilter"/>.</summary>
    public IReadOnlyList<string> Groups => [.. NamesOf(SearchFieldKind.Group).Distinct(StringComparer.Ordinal)];

    /// <summary>A name as it's compared: "Operating system", <c>operating_system</c> and <c>operatingSystem</c> are the same.</summary>
    public static string Normalize(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return string.Concat(name.Where(char.IsLetterOrDigit)).ToUpperInvariant();
    }

    /// <exception cref="JsonLogicException">The text can't be read; the message says why, for the person who wrote it.</exception>
    public static SearchText Parse(string text, IEnumerable<SearchField> fields)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(fields);
        var byName = fields.SelectMany(f => f.Names.Select(Normalize).Distinct().Select(n => (Name: n, Field: f))).ToLookup(p => p.Name, p => p.Field, StringComparer.Ordinal);
        var terms = new List<Term>();
        var words = new List<string>();
        var previous = Token.None;
        for (var at = 0; at < text.Length;)
        {
            if (char.IsWhiteSpace(text[at]))
            {
                at++;
                continue;
            }

            if (Condition().Match(text, at) is { Success: true } match && byName[Normalize(match.Groups["name"].Value)].ToList() is { Count: > 0 } named)
            {
                if (previous == Token.Or)
                {
                    throw OrNotSupported();
                }

                var values = ValuePattern().Matches(match.Groups["values"].Value)
                    .Select(v => v.Groups["quoted"].Success ? new Value(v.Groups["quoted"].Value, true) : new Value(v.Value, false));
                terms.Add(new Term(match.Groups["name"].Value, named, match.Groups["not"].Length > 0, match.Groups["op"].Value, [.. values]));
                at += match.Length;
                previous = Token.Condition;
                continue;
            }

            var word = Word().Match(text, at);
            var isOr = word.Value.Equals("or", StringComparison.OrdinalIgnoreCase);
            if (isOr && previous == Token.Condition)
            {
                throw OrNotSupported();
            }

            words.Add(word.Value);
            at += word.Length;
            previous = isOr ? Token.Or : Token.Word;
        }

        // Without conditions the text is passed on untouched.
        var parsed = new SearchText(terms, terms.Count == 0 ? text.Trim() : string.Join(' ', words));

        // Repeats count too: each one adds everybody it stands for to the query again.
        return parsed.NamesOf(SearchFieldKind.Person).Count() + parsed.NamesOf(SearchFieldKind.Group).Count() <= MaxNames
            ? parsed
            : throw new JsonLogicException($"A search can name at most {MaxNames} people and groups.");
    }

    /// <summary>
    /// Takes out the conditions on a field that isn't part of the record and only answers for the searcher (<c>name:me</c>):
    /// true for each that asks for theirs, false for each turned round. The caller applies them.
    /// </summary>
    /// <exception cref="JsonLogicException">A condition asks for something other than <c>me</c>.</exception>
    public IReadOnlyList<bool> TakeMine(SearchField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var taken = _terms.Where(t => t.Fields.Contains(field)).ToList();
        if (taken.Find(t => t.Operator is not (":" or "=" or "!=") || t.Values is not [var only] || !IsMe(only)) is { } wrong)
        {
            throw new JsonLogicException($"'{wrong.Name}' only works as '{wrong.Name}:me'. {PlainTextHint(wrong)}");
        }

        _terms.RemoveAll(taken.Contains);
        return [.. taken.Select(t => t.IsNegated == (t.Operator == "!="))];
    }

    /// <summary>The conditions as a JSON Logic filter; <c>true</c> when there are none.</summary>
    /// <param name="now">What <c>today</c> is.</param>
    /// <param name="zone">Where the days in the text begin and end.</param>
    /// <exception cref="JsonLogicException">A value doesn't fit its field.</exception>
    public JsonNode ToFilter(SearchNames names, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(zone);
        var days = new Days(LocalDays.DayOf(now, zone), zone);
        return _terms.Count == 0 ? JsonValue.Create(true) : Op("and", [.. _terms.Select(t => Write(t, names, days))]);
    }

    private enum Token
    {
        None,
        Word,
        Or,
        Condition,
    }

    private static JsonLogicException OrNotSupported() =>
        new("'or' only works between words. For several values of one field, separate them with commas: type:incident,problem.");

    private IEnumerable<string> NamesOf(SearchFieldKind kind) =>
        _terms.Where(t => t.Fields.Any(f => f.Kind == kind && !f.HidesNames)).SelectMany(t => t.Values).Where(v => !IsNone(v) && !IsAny(v) && !IsMe(v) && !IsId(v)).Select(v => v.Text);

    private static bool IsId(Value value) => Guid.TryParseExact(value.Text, "D", out _);

    private static bool IsNone(Value value) => !value.IsQuoted && (Is(value, "none") || Is(value, "empty"));

    private static bool IsAny(Value value) => !value.IsQuoted && value.Text == "*";

    private static bool IsMe(Value value) => !value.IsQuoted && Is(value, "me");

    private static bool Is(Value value, string text) => value.Text.Equals(text, StringComparison.OrdinalIgnoreCase);

    private static JsonNode Write(Term term, SearchNames names, Days days)
    {
        var test = Any(term.Values.Select(v => Write(term, v, names, days)));
        return term.IsNegated != (term.Operator == "!=") ? Op("!", test) : test;
    }

    private static JsonNode Write(Term term, Value value, SearchNames names, Days days)
    {
        // An item only has its own type's field, so it's without a value when every field with this name is empty.
        if (IsNone(value) && !IsOrder(term))
        {
            var empty = term.Fields.DistinctBy(f => f.Path).Select(f => (JsonNode)Op("==", Var(f), null)).ToArray();
            return empty is [var only] ? only : Op("and", [.. empty]);
        }

        // Types can use one name for different fields, a text here and a choice there: whichever understands the value counts.
        var tests = new List<JsonNode>();
        JsonLogicException? problem = null;
        foreach (var field in term.Fields)
        {
            try
            {
                tests.Add(Test(term, field, value, names, days));
            }
            catch (JsonLogicException ex)
            {
                problem ??= ex;
            }
        }

        return tests.Count == 0 ? throw problem! : Any(tests);
    }

    private static bool IsOrder(Term term) => term.Operator is "<" or "<=" or ">" or ">=";

    private static JsonNode Test(Term term, SearchField field, Value value, SearchNames names, Days days)
    {
        var isOrder = IsOrder(term);
        if (IsAny(value) && !isOrder)
        {
            return Op("!=", Var(field), null);
        }

        if (isOrder && field.Kind is not (SearchFieldKind.Number or SearchFieldKind.Date or SearchFieldKind.DateTime))
        {
            throw new JsonLogicException($"'{term.Name}' can't be compared with '{term.Operator}'. Use '{term.Name}:value'.");
        }

        return field.Kind switch
        {
            SearchFieldKind.Text => Op(term.Operator == ":" ? "contains" : "==", Var(field), value.Text),
            SearchFieldKind.Choice => Op("in", Var(field), List(Choice(term, field, value))),
            SearchFieldKind.MultiChoice => Any(Choice(term, field, value).Select(v => Op("in", v, Var(field)))),
            SearchFieldKind.Number => Number(term, field, value),
            SearchFieldKind.Boolean => Op("==", Var(field), Boolean(term, value)),
            SearchFieldKind.Person => Op("in", Var(field), List(IsMe(value) ? [Me(term, names)] : PersonIds(term, field, value, names))),
            SearchFieldKind.Group => Op("in", Var(field), List(GroupIds(term, field, value, names))),
            _ => Time(term, field, value, days),
        };
    }

    private static List<string> Choice(Term term, SearchField field, Value value)
    {
        // "C#" and "C++" are the same once normalized, so choices with the same symbols come first. Types can spell one choice
        // differently ("on_hold", "On-hold"), and all of those count.
        var close = Matching(WithSymbols);
        var found = (close.Count > 0 ? close : Matching(Normalize)).SelectMany(c => c.Values).Distinct(StringComparer.Ordinal).ToList();
        if (found.Count > 0)
        {
            return found;
        }

        var some = field.Choices.Select(c => c.Key).Distinct(StringComparer.Ordinal).Take(8).ToList();
        var known = some.Count == 0 ? "" : $" It can be {string.Join(", ", some)}{(field.Choices.Count > some.Count ? " and others" : "")}.";
        throw new JsonLogicException($"'{term.Name}' has no value '{value.Text}'.{known} {PlainTextHint(term)}");

        List<SearchChoice> Matching(Func<string, string> written)
        {
            var wanted = written(value.Text);
            return [.. field.Choices.Where(c => written(c.Key) == wanted || written(c.Label) == wanted)];
        }
    }

    /// <summary>As <see cref="Normalize"/>, but keeps the symbols that tell "C#" from "C++".</summary>
    private static string WithSymbols(string name) => string.Concat(name.Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '_'))).ToUpperInvariant();

    private static string PlainTextHint(Term term) => $"To search for the words themselves, put them in quotes: \"{term.Name}{term.Operator}…\".";

    private static string Me(Term term, SearchNames names) =>
        names.Me?.ToString() ?? throw new JsonLogicException($"'{term.Name}:me' only works for people who are signed in.");

    /// <summary>A name nobody has matches nothing, which an empty list does too.</summary>
    /// <exception cref="JsonLogicException">The name stands for too many to list them all.</exception>
    private static IReadOnlyList<string> Ids(Term term, IReadOnlyDictionary<string, IReadOnlyList<Guid>> known, Value value, int max)
    {
        if (Guid.TryParseExact(value.Text, "D", out var id))
        {
            return [id.ToString()];
        }

        var found = known.GetValueOrDefault(value.Text, []);
        return found.Count <= max
            ? [.. found.Select(i => i.ToString())]
            : throw new JsonLogicException(string.Create(CultureInfo.InvariantCulture, $"'{term.Name}:{value.Text}' matches more than {max:N0} names. Write more of the name."));
    }

    private static IReadOnlyList<string> PersonIds(Term term, SearchField field, Value value, SearchNames names) =>
        field.HidesNames && !IsId(value)
            ? throw new JsonLogicException($"'{term.Name}' can only be searched for 'me' or a person's id, because you can't look people up.")
            : Ids(term, names.People, value, names.MaxMatches);

    private static IReadOnlyList<string> GroupIds(Term term, SearchField field, Value value, SearchNames names) =>
        IsMe(value) ? throw new JsonLogicException($"'{term.Name}' is a group, so 'me' doesn't work: write the group's name. For a group with \"me\" in its name, put it in quotes: {term.Name}:\"me\".")
        : field.HidesNames && !IsId(value) ? throw new JsonLogicException($"'{term.Name}' can only be searched for a group's id, because you can't look groups up.")
        : Ids(term, names.Groups, value, names.MaxMatches);

    private static bool Boolean(Term term, Value value) => value.Text.ToUpperInvariant() switch
    {
        "YES" or "TRUE" => true,
        "NO" or "FALSE" => false,
        _ => throw new JsonLogicException($"'{term.Name}' is yes or no, not '{value.Text}'. {PlainTextHint(term)}"),
    };

    private static JsonObject Number(Term term, SearchField field, Value value)
    {
        if (term.Operator is ":" or "=" or "!=" && Range(value) is var (from, to))
        {
            return Op("and", Op(">=", Var(field), Parse(from)), Op("<=", Var(field), Parse(to)));
        }

        return Op(term.Operator is ":" or "!=" or "=" ? "==" : term.Operator, Var(field), Parse(value.Text));

        JsonNode Parse(string text)
        {
            var wanted = Normalize(text);
            var level = field.Choices.FirstOrDefault(c => c.Label.Equals(text, StringComparison.OrdinalIgnoreCase)) ?? field.Choices.FirstOrDefault(c => Normalize(c.Label) == wanted);
            var number = level?.Key ?? text;

            // Whole numbers are written as such: a column of them refuses "3.0".
            return long.TryParse(number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole) ? JsonValue.Create(whole)
                : decimal.TryParse(number, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var exact) ? JsonValue.Create(exact)
                : throw new JsonLogicException($"'{term.Name}' is a number, not '{text}'. {PlainTextHint(term)}");
        }
    }

    private static JsonObject Time(Term term, SearchField field, Value value, Days days)
    {
        if (Span().Match(value.Text) is { Success: true } span && !value.IsQuoted)
        {
            return Relative(term, field, span, days);
        }

        if (term.Operator is ":" or "=" or "!=")
        {
            var (from, to) = Range(value) is var (first, last) ? (Day(first), Day(last)) : (Day(value.Text), Day(value.Text));
            return Op("and", Op(">=", Var(field), Start(from)), Op("<", Var(field), Start(Next(to))));
        }

        // "After the 3rd" starts on the 4th, and "until the 3rd" includes it.
        var day = Day(value.Text);
        return term.Operator switch
        {
            ">" => Op(">=", Var(field), Start(Next(day))),
            "<=" => Op("<", Var(field), Start(Next(day))),
            _ => Op(term.Operator, Var(field), Start(day)),
        };

        string Start(DateOnly date) =>
            field.Kind == SearchFieldKind.DateTime
                ? LocalDays.StartOf(date, days.Zone).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)
                : Text(date);

        DateOnly Next(DateOnly date) => date < DateOnly.MaxValue ? date.AddDays(1) : date;

        DateOnly Day(string text) => text.ToUpperInvariant() switch
        {
            "TODAY" => days.Today,
            "YESTERDAY" => days.Today.AddDays(-1),
            "TOMORROW" => days.Today.AddDays(1),
            _ when DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) => date,
            _ => throw new JsonLogicException(
                $"'{term.Name}' is a date: write it as 2026-12-31, today, 7d (the last 7 days) or +7d (the next 7 days), not '{text}'. {PlainTextHint(term)}"),
        };
    }

    /// <summary><c>7d</c> is within the last 7 days, <c>&gt;7d</c> longer ago; <c>+7d</c> within the next 7 days, <c>&gt;+7d</c> later than that.</summary>
    private static JsonObject Relative(Term term, SearchField field, Match span, Days days)
    {
        var isNext = span.Groups["next"].Length > 0;
        if (!int.TryParse(span.Groups["amount"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
        {
            throw new JsonLogicException($"'{span.Value}' is too long a time.");
        }

        var unit = span.Groups["unit"].Value.ToUpperInvariant() switch
        {
            "H" => "hours",
            "W" => "weeks",
            _ => "days",
        };
        if (field.Kind == SearchFieldKind.Date && unit != "hours" && amount > MaxDays)
        {
            throw new JsonLogicException($"'{span.Value}' is too long a time.");
        }

        if (term.Operator is ">" or ">=")
        {
            return Op(isNext ? term.Operator : term.Operator.Replace('>', '<'), Var(field), Moment(amount, unit));
        }

        var now = Moment(0, "days");
        return isNext
            ? Op("and", Op(">=", Var(field), now), Op("<=", Var(field), Moment(amount, unit)))
            : Op("and", Op(">=", Var(field), Moment(amount, unit)), Op("<=", Var(field), now));

        // A calendar date is counted from the searcher's own day; a moment, from now.
        JsonNode Moment(int n, string of) => field.Kind == SearchFieldKind.Date && of != "hours"
            ? JsonValue.Create(Text(days.Today.AddDays((isNext ? n : -n) * (of == "weeks" ? 7 : 1))))
            : Op(isNext ? "fromNow" : "ago", n, of);
    }

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static (string From, string To)? Range(Value value)
    {
        var dots = value.IsQuoted ? -1 : value.Text.IndexOf("..", StringComparison.Ordinal);
        return dots > 0 && dots + 2 < value.Text.Length ? (value.Text[..dots], value.Text[(dots + 2)..]) : null;
    }

    private static JsonObject Var(SearchField field) => new() { ["var"] = field.Path };

    private static JsonArray List(IEnumerable<string> values) => [.. values.Select(v => (JsonNode)JsonValue.Create(v))];

    private static JsonObject Op(string name, params JsonNode?[] arguments) => new() { [name] = new JsonArray(arguments) };

    private static JsonNode Any(IEnumerable<JsonNode> tests) => tests.ToArray() is [var only] ? only : Op("or", [.. tests]);

    [GeneratedRegex("""\G(?<not>-?)(?<name>[\p{L}][\p{L}\p{N}_.-]*)(?<op>:|[<>]=?|!?=)(?<values>(?:"[^"]+"|[^\s,"]+)(?:,(?:"[^"]+"|[^\s,"]+))*)(?=\s|$)""", RegexOptions.CultureInvariant)]
    private static partial Regex Condition();

    [GeneratedRegex("\"(?<quoted>[^\"]+)\"|[^\\s,\"]+", RegexOptions.CultureInvariant)]
    private static partial Regex ValuePattern();

    /// <summary>A quoted phrase, with whatever touches it, or a word.</summary>
    [GeneratedRegex("""\G(?:"[^"]*(?:"|$)|[^\s"]+)+""", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    [GeneratedRegex(@"\A(?<next>\+?)(?<amount>\d+)(?<unit>[hdwHDW])\z", RegexOptions.CultureInvariant)]
    private static partial Regex Span();
}
