namespace Noetrum.Persistence.Tests;

public sealed class TextSearchTests
{
    [Theory]
    [InlineData("printer", "(\"printer\")")]
    [InlineData("printer jammed", "(\"printer\" AND \"jammed\")")]
    [InlineData("printer -jammed", "(\"printer\" AND NOT \"jammed\")")]
    [InlineData("-jammed printer", "(\"printer\" AND NOT \"jammed\")")]
    [InlineData("\"paper jam\" OR toner", "(\"paper jam\") OR (\"toner\")")]
    [InlineData("\"or\"", "(\"or\")")]
    [InlineData("INC-0042", "(\"INC 0042\")")]
    [InlineData("a\" OR \"b\") --", "(\"a\" AND \"OR\" AND \"b\")")]
    [InlineData("unclosed \"quote here", "(\"unclosed\" AND \"quote here\")")]
    [InlineData("überprüfung", "(\"überprüfung\")")]
    [InlineData("-jammed", null)]
    [InlineData("&|!():*", null)]
    [InlineData("or or", null)]
    public void Web_search_becomes_a_contains_condition(string text, string? expected) =>
        Assert.Equal(expected, TextSearch.ToContains(text));

    [Theory]
    [InlineData("-jammed", "(\"jammed\")")]
    [InlineData("-jammed -\"paper tray\"", "(\"jammed\" OR \"paper tray\")")]
    [InlineData("printer or -jammed", "(\"jammed\")")]
    [InlineData("-jammed or -toner", "(\"jammed\") AND (\"toner\")")]
    [InlineData("printer -jammed", null)]
    [InlineData("-&", null)]
    public void Excluding_words_without_wanting_any_becomes_a_condition_to_negate(string text, string? expected) =>
        Assert.Equal(expected, TextSearch.ToContainsUnwanted(text));

    [Fact]
    public void Alternatives_tell_wanted_and_excluded_words_apart()
    {
        Assert.Equal([("vpn \"paper jam\"", "\"ink\" or \"red toner\"", "ink")], Read("vpn -ink \"paper jam\" -\"red toner\""));
        Assert.Equal([("vpn", null, ""), (null, "\"ink\" or \"INC-12\"", "ink,INC-12")], Read("vpn or -ink -INC-12"));
        Assert.Empty(TextSearch.Alternatives("&|!():* or -!"));

        static IEnumerable<(string?, string?, string)> Read(string text) =>
            TextSearch.Alternatives(text).Select(a => (a.Wanted, a.Unwanted, string.Join(',', a.UnwantedWords)));
    }
}
