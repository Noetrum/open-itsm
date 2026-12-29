using System.Text.Json.Nodes;
using Noetrum.Client.Models;
using JsonObject = System.Text.Json.Nodes.JsonObject;

namespace Noetrum.Connectors.Chat;

/// <summary>
/// One message about a work item. Titles and names are written by people, so they're only ever sent as plain text: a
/// ticket can't put a link, a mention or formatting in the channel.
/// </summary>
internal sealed record ChatMessage(string Headline, string Number, string? Title, string Details, Uri Link)
{
    /// <summary>Well above a title's length, and far below what Teams and Slack accept.</summary>
    private const int MaxTextLength = 500;

    public static ChatMessage Create(ChatEvent kind, WorkItemDto item, string? approvalStatus, bool showTitle, Uri webUrl)
    {
        var number = item.Number ?? "Work item";
        var headline = kind switch
        {
            ChatEvent.Created => $"{number} was created",
            ChatEvent.Assigned => item.AssignmentGroup?.Name is { } group ? $"{number} was routed to {group}" : $"{number} no longer has a group",
            ChatEvent.StatusChanged => $"{number} is now {item.StatusLabel}",
            ChatEvent.NoteAdded => $"{number} has a new note",
            ChatEvent.ApprovalRequested => $"{number} needs approval",
            ChatEvent.ApprovalCompleted => approvalStatus switch
            {
                "Approved" => $"{number} was approved",
                "Rejected" => $"{number} was rejected",
                "Cancelled" => $"The approval of {number} was cancelled",
                _ => $"The approval of {number} is complete",
            },
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown event."),
        };

        string?[] details = [item.Priority is { } priority ? $"P{priority}" : null, item.StatusLabel, item.AssignmentGroup?.Name, item.Assignee?.DisplayName];
        return new ChatMessage(
            Shorten(headline), number, showTitle && !string.IsNullOrWhiteSpace(item.Title) ? Shorten(item.Title) : null,
            Shorten(string.Join(" · ", details.Where(d => !string.IsNullOrWhiteSpace(d)))), new Uri(webUrl, $"work-items/{item.Id}"));
    }

    public JsonObject ToPayload(ChatKind kind) => kind switch
    {
        ChatKind.Teams => ToTeams(),
        ChatKind.Slack => ToSlack(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown chat."),
    };

    /// <summary>An Adaptive Card. A TextBlock would read Markdown; a TextRun shows its text as it is.</summary>
    private JsonObject ToTeams()
    {
        static JsonObject Line(string text, string style, JsonNode value) => new()
        {
            ["type"] = "RichTextBlock",
            ["inlines"] = new JsonArray(new JsonObject { ["type"] = "TextRun", ["text"] = text, [style] = value }),
        };

        var body = new JsonArray(Line(Headline, "weight", "Bolder"));
        if (Title is not null)
        {
            body.Add(Line(Title, "size", "Default"));
        }

        body.Add(Line(Details, "isSubtle", true));
        return new JsonObject
        {
            ["type"] = "message",
            ["attachments"] = new JsonArray(new JsonObject
            {
                ["contentType"] = "application/vnd.microsoft.card.adaptive",
                ["content"] = new JsonObject
                {
                    ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
                    ["type"] = "AdaptiveCard",
                    ["version"] = "1.4",
                    ["body"] = body,
                    ["actions"] = new JsonArray(new JsonObject { ["type"] = "Action.OpenUrl", ["title"] = $"Open {Number}", ["url"] = Link.AbsoluteUri }),
                },
            }),
        };
    }

    private JsonObject ToSlack()
    {
        static JsonObject Plain(string text) => new() { ["type"] = "plain_text", ["text"] = text, ["emoji"] = false };

        var blocks = new JsonArray(new JsonObject
        {
            ["type"] = "section",
            ["text"] = new JsonObject { ["type"] = "mrkdwn", ["text"] = $"*{EscapeSlack(Headline)}*  <{Link.AbsoluteUri}|Open>", ["verbatim"] = true },
        });
        if (Title is not null)
        {
            blocks.Add(new JsonObject { ["type"] = "section", ["text"] = Plain(Title) });
        }

        blocks.Add(new JsonObject { ["type"] = "context", ["elements"] = new JsonArray(Plain(Details)) });
        return new JsonObject
        {
            // Shown in notifications.
            ["text"] = EscapeSlack(Title is null ? Headline : $"{Headline}: {Title}"),
            ["blocks"] = blocks,
            ["unfurl_links"] = false,
        };
    }

    /// <summary>Slack's own rule: with these three escaped, text can't hold links or mentions such as <c>&lt;!channel&gt;</c>.</summary>
    private static string EscapeSlack(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal);

    private static string Shorten(string text) => text.Length <= MaxTextLength ? text : $"{text[..(char.IsHighSurrogate(text[MaxTextLength - 2]) ? MaxTextLength - 2 : MaxTextLength - 1)]}…";
}
