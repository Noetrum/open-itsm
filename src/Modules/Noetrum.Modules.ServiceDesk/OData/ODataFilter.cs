using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Noetrum.Modules.ServiceDesk.OData;

/// <summary>
/// Turns an OData <c>$filter</c> into the JSON Logic the work item list already takes, so there's one place that decides
/// what can be queried and how. Supports comparisons of a column with a value, <c>in</c>, <c>contains</c>, <c>and</c>,
/// <c>or</c>, <c>not</c> and parentheses.
/// </summary>
internal sealed class ODataFilter
{
    public const int MaxLength = 4096;

    /// <summary>Nested parentheses and nots, so a hostile filter can't exhaust the stack.</summary>
    public const int MaxDepth = 32;

    private static readonly Dictionary<string, string> Comparisons = new(StringComparer.Ordinal)
    {
        ["eq"] = "==",
        ["ne"] = "!=",
        ["gt"] = ">",
        ["ge"] = ">=",
        ["lt"] = "<",
        ["le"] = "<=",
    };

    private readonly List<Token> _tokens;
    private int _position;
    private int _depth;

    private ODataFilter(List<Token> tokens) => _tokens = tokens;

    private enum TokenKind
    {
        Word,
        Text,
        Symbol,
        End,
    }

    private readonly record struct Token(TokenKind Kind, string Value);

    private Token Current => _tokens[_position];

    /// <summary>The filter as JSON Logic text.</summary>
    public static string ToJsonLogic(string filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.Length > MaxLength)
        {
            throw ODataException.Invalid($"$filter must be at most {MaxLength} characters.");
        }

        var parser = new ODataFilter(Tokenize(filter));
        var rule = parser.Or();
        return parser.Current.Kind == TokenKind.End ? rule.ToJsonString() : throw parser.Unexpected();
    }

    private JsonNode Or() => Joined("or", And);

    private JsonNode And() => Joined("and", Unary);

    private JsonNode Joined(string word, Func<JsonNode> next)
    {
        var terms = new JsonArray(next());
        while (TakeWord(word))
        {
            terms.Add(next());
        }

        if (terms.Count > 1)
        {
            return new JsonObject { [word] = terms };
        }

        var only = terms[0]!;
        terms.Clear();
        return only;
    }

    private JsonNode Unary()
    {
        if (++_depth > MaxDepth)
        {
            throw ODataException.Invalid($"$filter is nested more than {MaxDepth} levels deep.");
        }

        try
        {
            if (TakeWord("not"))
            {
                return new JsonObject { ["!"] = new JsonArray(Unary()) };
            }

            if (TakeSymbol("("))
            {
                var inner = Or();
                Expect(")");
                return inner;
            }

            return Comparison();
        }
        finally
        {
            _depth--;
        }
    }

    private JsonNode Comparison()
    {
        var name = TakeName();
        if (TakeSymbol("("))
        {
            return Function(name);
        }

        var column = Filterable(name);
        var operation = TakeName();
        if (operation == "in")
        {
            return new JsonObject { ["in"] = new JsonArray(Field(column), List(column)) };
        }

        if (!Comparisons.TryGetValue(operation, out var symbol))
        {
            throw ODataException.Unsupported($"$filter can't use '{operation}'. Use eq, ne, gt, ge, lt, le or in after a column.");
        }

        // The list refuses to compare a field that always has a value with null, but Power Query does it to leave out blanks.
        var value = Literal(column);
        return value is null && (column.Required || operation is not ("eq" or "ne"))
            ? JsonValue.Create(operation == "ne")
            : new JsonObject { [symbol] = new JsonArray(Field(column), value) };
    }

    private JsonObject Function(string name)
    {
        if (name != "contains")
        {
            throw ODataException.Unsupported($"$filter can't use the function '{name}'. The only one is contains.");
        }

        var column = Filterable(TakeName());
        Expect(",");
        if (column.Type != ODataColumn.Text || Current.Kind != TokenKind.Text)
        {
            throw ODataException.Invalid("contains takes a text column and a text in quotes.");
        }

        var text = Take().Value;
        Expect(")");

        // JSON Logic's "in" on text matches case exactly, as OData's contains does.
        return new JsonObject { ["in"] = new JsonArray(text, Field(column)) };
    }

    private JsonArray List(ODataColumn column)
    {
        Expect("(");
        var values = new JsonArray(Literal(column));
        while (TakeSymbol(","))
        {
            values.Add(Literal(column));
        }

        Expect(")");
        return values;
    }

    private JsonNode? Literal(ODataColumn column)
    {
        var token = Take();
        if (token is { Kind: TokenKind.Word, Value: "null" })
        {
            return null;
        }

        var value = token.Value;
        switch (column.Type)
        {
            case ODataColumn.Text when token.Kind == TokenKind.Text:
                return value;
            case ODataColumn.Number when token.Kind == TokenKind.Word && int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number):
                return number;
            case ODataColumn.Flag when token is { Kind: TokenKind.Word, Value: "true" or "false" }:
                return value == "true";
            case ODataColumn.Identifier when token.Kind == TokenKind.Word && Guid.TryParseExact(value, "D", out var id):
                return id.ToString();
            case ODataColumn.Time when token.Kind == TokenKind.Word
                && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time):
                return time.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            default:
                throw ODataException.Invalid($"'{value}' isn't a value for {column.Name}, which is {column.Type}.{(column.Type == ODataColumn.Text ? " Put text in single quotes." : "")}");
        }
    }

    private static ODataColumn Filterable(string name)
    {
        var column = ODataColumn.Find(name);
        return column.FilterField is null ? throw ODataException.Unsupported($"The feed can't be filtered on {name}.") : column;
    }

    private static JsonObject Field(ODataColumn column) => new() { ["var"] = column.FilterField };

    private Token Take() => Current.Kind == TokenKind.End ? throw Unexpected() : _tokens[_position++];

    private string TakeName() => Current.Kind == TokenKind.Word ? Take().Value : throw Unexpected();

    private bool TakeWord(string word) => TakeIf(TokenKind.Word, word);

    private bool TakeSymbol(string symbol) => TakeIf(TokenKind.Symbol, symbol);

    private bool TakeIf(TokenKind kind, string value)
    {
        if (Current.Kind != kind || Current.Value != value)
        {
            return false;
        }

        _position++;
        return true;
    }

    private void Expect(string symbol)
    {
        if (!TakeSymbol(symbol))
        {
            throw Unexpected();
        }
    }

    private ODataException Unexpected() =>
        ODataException.Invalid(Current.Kind == TokenKind.End ? "$filter ends too early." : $"$filter can't be read at '{Current.Value}'.");

    private static List<Token> Tokenize(string filter)
    {
        var tokens = new List<Token>();
        for (var i = 0; i < filter.Length;)
        {
            var c = filter[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c is '(' or ')' or ',')
            {
                tokens.Add(new Token(TokenKind.Symbol, c.ToString()));
                i++;
            }
            else if (c == '\'')
            {
                var text = new StringBuilder();
                for (i++; ; i++)
                {
                    if (i >= filter.Length)
                    {
                        throw ODataException.Invalid("$filter has a text without its closing quote.");
                    }

                    if (filter[i] == '\'')
                    {
                        // Two quotes in a text stand for one.
                        if (i + 1 >= filter.Length || filter[i + 1] != '\'')
                        {
                            break;
                        }

                        i++;
                    }

                    text.Append(filter[i]);
                }

                i++;
                tokens.Add(new Token(TokenKind.Text, text.ToString()));
            }
            else
            {
                var start = i;
                while (i < filter.Length && !char.IsWhiteSpace(filter[i]) && filter[i] is not ('(' or ')' or ',' or '\''))
                {
                    i++;
                }

                tokens.Add(new Token(TokenKind.Word, filter[start..i]));
            }
        }

        tokens.Add(new Token(TokenKind.End, string.Empty));
        return tokens;
    }
}
