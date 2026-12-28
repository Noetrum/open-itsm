using Noetrum.Client.Models;

namespace Noetrum.Connectors.Chat.Tests;

public sealed class ChatMessageTests
{
    private static readonly Uri Web = new("https://itsm.example.com/desk/");
    private static readonly Guid Id = Guid.Parse("01a2bead-1958-74d1-9d38-58cd80c672db");

    private static WorkItemDto Item(string title = "Printer on fire") => new()
    {
        Id = Id,
        Number = "INC000123",
        Title = title,
        Priority = 2,
        StatusLabel = "On hold",
        AssignmentGroup = new GroupRefDto { Key = "network", Name = "Network" },
        Assignee = new PersonRefDto { DisplayName = "Ann" },
    };

    private static ChatMessage Message(ChatEvent kind = ChatEvent.Created, string title = "Printer on fire", bool showTitle = true, string? approval = null) =>
        ChatMessage.Create(kind, Item(title), approval, showTitle, Web);

    [Theory]
    [InlineData("Created", null, "INC000123 was created")]
    [InlineData("Assigned", null, "INC000123 was routed to Network")]
    [InlineData("StatusChanged", null, "INC000123 is now On hold")]
    [InlineData("NoteAdded", null, "INC000123 has a new note")]
    [InlineData("ApprovalRequested", "Pending", "INC000123 needs approval")]
    [InlineData("ApprovalCompleted", "Rejected", "INC000123 was rejected")]
    [InlineData("ApprovalCompleted", "SomethingNew", "The approval of INC000123 is complete")]
    public void The_headline_says_what_happened(string kind, string? approval, string expected)
    {
        var message = Message(Enum.Parse<ChatEvent>(kind), approval: approval);
        Assert.Equal(expected, message.Headline);
        Assert.Equal("P2 · On hold · Network · Ann", message.Details);
        Assert.Equal($"https://itsm.example.com/desk/work-items/{Id}", message.Link.AbsoluteUri);
    }

    [Fact]
    public void Slack_text_from_a_ticket_cannot_mention_or_link()
    {
        var payload = Message(title: "<!channel> & <https://evil.example|click>").ToPayload(ChatKind.Slack);
        Assert.Equal("INC000123 was created: &lt;!channel&gt; &amp; &lt;https://evil.example|click&gt;", (string?)payload["text"]);
        var blocks = payload["blocks"]!.AsArray();
        Assert.Equal("plain_text", (string?)blocks[1]!["text"]!["type"]);
        Assert.Equal("plain_text", (string?)blocks[2]!["elements"]![0]!["type"]);

        // The only Markdown block holds nothing but the headline and the connector's own link.
        Assert.Equal($"*INC000123 was created*  <https://itsm.example.com/desk/work-items/{Id}|Open>", (string?)blocks[0]!["text"]!["text"]);
    }

    [Fact]
    public void A_group_name_is_escaped_in_the_Slack_headline()
    {
        var item = Item();
        item.AssignmentGroup!.Name = "<!here>";
        var payload = ChatMessage.Create(ChatEvent.Assigned, item, null, showTitle: true, Web).ToPayload(ChatKind.Slack);
        Assert.StartsWith("*INC000123 was routed to &lt;!here&gt;*", (string?)payload["blocks"]![0]!["text"]!["text"], StringComparison.Ordinal);
    }

    [Fact]
    public void Teams_gets_a_card_that_does_not_read_Markdown()
    {
        var payload = Message(title: "[click](https://evil.example)").ToPayload(ChatKind.Teams);
        var attachment = Assert.Single(payload["attachments"]!.AsArray())!;
        Assert.Equal("application/vnd.microsoft.card.adaptive", (string?)attachment["contentType"]);
        var body = attachment["content"]!["body"]!.AsArray();
        Assert.All(body, block => Assert.Equal("RichTextBlock", (string?)block!["type"]));
        Assert.Equal("[click](https://evil.example)", (string?)body[1]!["inlines"]![0]!["text"]);
        Assert.Equal($"https://itsm.example.com/desk/work-items/{Id}", (string?)attachment["content"]!["actions"]![0]!["url"]);
    }

    [Theory]
    [InlineData("Teams")]
    [InlineData("Slack")]
    public void Titles_can_be_left_out(string kind) =>
        Assert.DoesNotContain("fire", Message(showTitle: false).ToPayload(Enum.Parse<ChatKind>(kind)).ToJsonString(), StringComparison.Ordinal);

    [Fact]
    public void Long_text_is_cut_between_characters()
    {
        var title = Message(title: new string('x', 498) + "😀😀").Title!;
        Assert.Equal(new string('x', 498) + "…", title);
    }
}
