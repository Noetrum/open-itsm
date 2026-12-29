using System.Text.Json.Nodes;

namespace Noetrum.Connectors.Jira;

/// <summary>
/// Plain text as an Atlassian document. Text in a document is only text, so nothing people type is taken for markup, a
/// mention or an embedded link.
/// </summary>
internal static class JiraDocument
{
    /// <param name="description">Plain text. Blank lines separate paragraphs.</param>
    /// <param name="number">The work item's number, which becomes the link at the end.</param>
    public static JsonObject Create(string description, string number, Uri link)
    {
        var content = new JsonArray();
        foreach (var paragraph in description.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            content.Add(Paragraph(Lines(paragraph)));
        }

        var reference = Text(number);
        reference["marks"] = new JsonArray(new JsonObject { ["type"] = "link", ["attrs"] = new JsonObject { ["href"] = link.AbsoluteUri } });
        content.Add(Paragraph([Text("Sent from Noetrum: "), reference]));
        return new JsonObject { ["type"] = "doc", ["version"] = 1, ["content"] = content };
    }

    private static IEnumerable<JsonObject> Lines(string paragraph)
    {
        var lines = paragraph.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                yield return new JsonObject { ["type"] = "hardBreak" };
            }

            // Jira refuses empty text.
            if (lines[i].Length > 0)
            {
                yield return Text(lines[i]);
            }
        }
    }

    private static JsonObject Paragraph(IEnumerable<JsonObject> content) => new() { ["type"] = "paragraph", ["content"] = new JsonArray([.. content]) };

    private static JsonObject Text(string text) => new() { ["type"] = "text", ["text"] = text };
}
