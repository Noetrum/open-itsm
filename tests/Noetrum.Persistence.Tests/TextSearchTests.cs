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
}
