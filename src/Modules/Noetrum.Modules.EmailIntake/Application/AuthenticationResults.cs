namespace Noetrum.Modules.EmailIntake.Application;

/// <summary>One "method=result" clause of an Authentication-Results header, with its properties (such as <c>header.from</c>).</summary>
internal sealed record AuthResultClause(string Method, string Result, IReadOnlyDictionary<string, string> Properties);

/// <summary>
/// An Authentication-Results header (RFC 8601), parsed strictly enough that a value inside one clause (an address,
/// a comment, a quoted string) can never pass for another clause's verdict.
/// </summary>
internal sealed record AuthenticationResults(string? AuthServId, IReadOnlyList<AuthResultClause> Clauses)
{
    /// <summary>Parses the header value; null when it isn't well formed, so it never counts as a pass.</summary>
    public static AuthenticationResults? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 16_384)
        {
            return null;
        }

        if (SplitClauses(value) is not { Count: > 0 } segments)
        {
            return null;
        }

        // The first segment is "authserv-id [version]"; Exchange Online leaves the id out and starts with a clause.
        var clauses = new List<AuthResultClause>();
        string? authServId = null;
        var first = segments[0];
        var firstTokens = Tokens(first);
        var start = 0;
        if (firstTokens.Count > 0 && !firstTokens[0].Contains('=', StringComparison.Ordinal))
        {
            authServId = firstTokens[0];
            start = 1;
            if (firstTokens.Count > 1 && firstTokens[1].All(char.IsAsciiDigit))
            {
                start = 2;
            }

            if (firstTokens.Count > start)
            {
                // A clause on the same segment as the id isn't valid RFC 8601.
                return null;
            }
        }
        else if (ParseClause(firstTokens) is { } clause)
        {
            clauses.Add(clause);
        }
        else if (firstTokens.Count > 0)
        {
            return null;
        }

        foreach (var segment in segments.Skip(1))
        {
            var tokens = Tokens(segment);
            if (tokens.Count == 0)
            {
                continue;
            }

            if (ParseClause(tokens) is not { } clause)
            {
                return null;
            }

            clauses.Add(clause);
        }

        return new AuthenticationResults(authServId, clauses);
    }

    /// <summary>Splits on ';' outside quoted strings, dropping (nested) comments. Null when quotes or comments don't close.</summary>
    private static List<string>? SplitClauses(string value)
    {
        var segments = new List<string>();
        var current = new System.Text.StringBuilder();
        var depth = 0;
        var quoted = false;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (quoted)
            {
                if (c == '\\' && i + 1 < value.Length)
                {
                    current.Append(value[++i]);
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    // Whitespace inside quotes stays part of the one value.
                    current.Append(char.IsWhiteSpace(c) ? QuotedSpace : c);
                }

                continue;
            }

            switch (c)
            {
                case '(':
                    // A comment separates tokens like whitespace does.
                    current.Append(depth++ == 0 ? ' ' : string.Empty);
                    break;
                case ')':
                    if (--depth < 0)
                    {
                        return null;
                    }

                    break;
                case '\\' when depth > 0 && i + 1 < value.Length:
                    i++;
                    break;
                case '"' when depth == 0:
                    quoted = true;
                    break;
                case ';' when depth == 0:
                    segments.Add(current.ToString());
                    current.Clear();
                    break;
                default:
                    if (depth == 0)
                    {
                        current.Append(c);
                    }

                    break;
            }
        }

        if (depth != 0 || quoted)
        {
            return null;
        }

        segments.Add(current.ToString());
        return segments;
    }

    private const char QuotedSpace = '\u0001';

    private static List<string> Tokens(string segment) =>
        [.. segment.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>"method[/version]=result" then "ptype.property=value" pairs; anything else makes the clause invalid.</summary>
    private static AuthResultClause? ParseClause(List<string> tokens)
    {
        if (tokens.Count == 0 || Pair(tokens[0]) is not var (method, result) || method.Contains('.', StringComparison.Ordinal))
        {
            return null;
        }

        var slash = method.IndexOf('/', StringComparison.Ordinal);
        method = (slash < 0 ? method : method[..slash]).ToLowerInvariant();
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in tokens.Skip(1))
        {
            if (Pair(token) is not var (name, propertyValue))
            {
                // "reason=..." values and the like can hold spaces only when quoted; a stray word is malformed.
                return null;
            }

            // A repeated property is ambiguous: refuse it rather than pick one.
            if (!properties.TryAdd(name, propertyValue))
            {
                return null;
            }
        }

        return new AuthResultClause(method, result.ToLowerInvariant(), properties);
    }

    private static (string Name, string Value)? Pair(string token)
    {
        var equals = token.IndexOf('=', StringComparison.Ordinal);
        return equals <= 0 || equals == token.Length - 1 ? null : (token[..equals], token[(equals + 1)..].Replace(QuotedSpace, ' '));
    }
}
