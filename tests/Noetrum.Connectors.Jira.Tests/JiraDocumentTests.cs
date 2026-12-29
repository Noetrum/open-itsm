namespace Noetrum.Connectors.Jira.Tests;

public sealed class JiraDocumentTests
{
    private static readonly Uri Link = new("https://itsm.example.com/work-items/1");

    [Fact]
    public void Text_keeps_its_paragraphs_and_line_breaks_and_ends_with_a_link()
    {
        var document = JiraDocument.Create("One\r\ntwo\n\n\n[~admin] *bold*", "INC000001", Link);
        var expected = """{"type":"doc","version":1,"content":[{"type":"paragraph","content":[{"type":"text","text":"One"},{"type":"hardBreak"},{"type":"text","text":"two"}]},{"type":"paragraph","content":[{"type":"text","text":"[~admin] *bold*"}]},{"type":"paragraph","content":[{"type":"text","text":"Sent from Noetrum: "},{"type":"text","text":"INC000001","marks":[{"type":"link","attrs":{"href":"https://itsm.example.com/work-items/1"}}]}]}]}""";
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(expected), document), document.ToJsonString());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \n\n ")]
    public void Without_a_description_only_the_link_remains(string description) =>
        Assert.Single(JiraDocument.Create(description, "INC000001", Link)["content"]!.AsArray());
}
