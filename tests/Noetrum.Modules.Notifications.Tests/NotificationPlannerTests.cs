using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.ServiceDesk.Contracts;

namespace Noetrum.Modules.Notifications.Tests;

public sealed class NotificationPlannerTests
{
    private static readonly Guid Requester = Guid.Parse("00000000-0000-0000-0000-00000000a11c");
    private static readonly Guid Agent = Guid.Parse("00000000-0000-0000-0000-000000000b0b");
    private static readonly Guid Other = Guid.Parse("00000000-0000-0000-0000-00000000ca01");
    private static readonly Guid Group = Guid.Parse("00000000-0000-0000-0001-000000000001");

    private static ItemFacts Item(Guid? assignee = null, Guid? group = null) => new(Guid.NewGuid(), "INC000042", "VPN drops", Requester, assignee, group);

    private static EventFacts Event(string type, Guid? actor, string[]? changed = null, string? category = null, NoteFacts? note = null) =>
        new(type, actor, changed ?? [], category, note);

    private static (Guid, NotificationKind)[] People(NotificationPlan plan) => [.. plan.People.Select(p => (p.RecipientId, p.Kind))];

    [Fact]
    public void Creation_acknowledges_the_requester_and_tells_the_assignee()
    {
        var plan = NotificationPlanner.Plan(Event(WorkItemEvents.Created, Requester), Item(assignee: Agent, group: Group));

        Assert.Equal([(Requester, NotificationKind.Received), (Agent, NotificationKind.AssignedToYou)], People(plan));
        Assert.Null(plan.GroupKind);
    }

    [Fact]
    public void Creation_routed_to_a_group_tells_the_group()
    {
        var plan = NotificationPlanner.Plan(Event(WorkItemEvents.Created, Other), Item(group: Group));
        Assert.Equal([(Requester, NotificationKind.Received)], People(plan));
        Assert.Equal(NotificationKind.AssignedToGroup, plan.GroupKind);
    }

    [Fact]
    public void Nobody_hears_about_their_own_assignment()
    {
        var plan = NotificationPlanner.Plan(Event(WorkItemEvents.Updated, Agent, ["assigneeId", "status"]), Item(assignee: Agent, group: Group));
        Assert.Empty(plan.People);
        Assert.Null(plan.GroupKind);

        var byLead = NotificationPlanner.Plan(Event(WorkItemEvents.Updated, Other, ["assigneeId"]), Item(assignee: Agent, group: Group));
        Assert.Equal([(Agent, NotificationKind.AssignedToYou)], People(byLead));
    }

    [Fact]
    public void Routing_to_a_new_group_tells_it_only_while_unassigned()
    {
        Assert.Equal(NotificationKind.AssignedToGroup, NotificationPlanner.Plan(Event(WorkItemEvents.Updated, Other, ["assignmentGroupId"]), Item(group: Group)).GroupKind);
        Assert.Null(NotificationPlanner.Plan(Event(WorkItemEvents.Updated, Other, ["assigneeId"]), Item(group: Group)).GroupKind);
        Assert.Empty(NotificationPlanner.Plan(Event(WorkItemEvents.Updated, Other, ["title", "priority"]), Item(assignee: Agent)).People);
    }

    [Fact]
    public void Resolution_tells_the_requester_unless_they_resolved_it()
    {
        Assert.Equal([(Requester, NotificationKind.Resolved)], People(NotificationPlanner.Plan(Event(WorkItemEvents.StateChanged, Agent, category: "Resolved"), Item(assignee: Agent))));
        Assert.Empty(NotificationPlanner.Plan(Event(WorkItemEvents.StateChanged, Requester, category: "Resolved"), Item()).People);
        Assert.Empty(NotificationPlanner.Plan(Event(WorkItemEvents.StateChanged, Agent, category: "Active"), Item()).People);
    }

    [Fact]
    public void Internal_notes_never_reach_the_requester()
    {
        var note = new NoteFacts(Guid.NewGuid(), IsPublic: false, Other, "Looks like RADIUS");
        var plan = NotificationPlanner.Plan(Event(WorkItemEvents.NoteAdded, Other, note: note), Item(assignee: Agent, group: Group));

        Assert.Equal([(Agent, NotificationKind.NoteAdded)], People(plan));
        Assert.Null(plan.GroupKind);
    }

    [Fact]
    public void Public_notes_reach_the_requester_and_the_assignee()
    {
        var note = new NoteFacts(Guid.NewGuid(), IsPublic: true, Agent, "On it");
        Assert.Equal([(Requester, NotificationKind.Replied)], People(NotificationPlanner.Plan(Event(WorkItemEvents.NoteAdded, Agent, note: note), Item(assignee: Agent))));

        var byOther = new NoteFacts(Guid.NewGuid(), IsPublic: true, Other, "Me too");
        Assert.Equal([(Requester, NotificationKind.Replied), (Agent, NotificationKind.NoteAdded)],
            People(NotificationPlanner.Plan(Event(WorkItemEvents.NoteAdded, Other, note: byOther), Item(assignee: Agent))));
    }

    [Fact]
    public void A_requesters_reply_on_an_unassigned_item_reaches_the_group()
    {
        var note = new NoteFacts(Guid.NewGuid(), IsPublic: true, Requester, "Still broken");
        var plan = NotificationPlanner.Plan(Event(WorkItemEvents.NoteAdded, Requester, note: note), Item(group: Group));

        Assert.Empty(plan.People);
        Assert.Equal(NotificationKind.NoteAdded, plan.GroupKind);

        var agentNote = new NoteFacts(Guid.NewGuid(), IsPublic: false, Agent, "Internal");
        Assert.Null(NotificationPlanner.Plan(Event(WorkItemEvents.NoteAdded, Agent, note: agentNote), Item(group: Group)).GroupKind);
    }

    [Fact]
    public void Someone_who_is_both_requester_and_assignee_hears_once()
    {
        var plan = NotificationPlanner.Plan(Event(WorkItemEvents.Created, Other), Item(assignee: Requester));
        Assert.Equal([(Requester, NotificationKind.Received)], People(plan));
    }
}

public sealed class NotificationTextTests
{
    private static Notification Sample(string summary = "Nina replied on INC000042") =>
        new(Guid.NewGuid(), Guid.NewGuid(), NotificationKind.Replied, Guid.Parse("0190f0a0-0000-7000-8000-000000000001"), "INC000042", summary, "VPN drops", null, Guid.NewGuid(), DateTimeOffset.UnixEpoch);

    [Fact]
    public void Subjects_cant_carry_line_breaks()
    {
        var subject = NotificationText.Subject(Sample("Nina\r\nBcc: victim@example.com replied"));
        Assert.DoesNotContain('\r', subject);
        Assert.DoesNotContain('\n', subject);
        Assert.Equal("[INC000042] Nina Bcc: victim@example.com replied", subject);
    }

    [Fact]
    public void Excerpts_are_short_single_lines()
    {
        Assert.Equal("Line one Line two", NotificationText.Excerpt("Line one\n\nLine two"));
        var excerpt = NotificationText.Excerpt(string.Join(' ', Enumerable.Repeat("word", 300)));
        Assert.True(excerpt.Length <= Notification.ExcerptMaxLength);
        Assert.EndsWith("…", excerpt, StringComparison.Ordinal);
    }

    [Fact]
    public void Emails_link_to_the_item_and_include_only_what_they_are_given()
    {
        var body = NotificationText.EmailBody(Sample(), new Uri("https://itsm.example.com/"), fullNote: null);
        Assert.Contains("https://itsm.example.com/work-items/0190f0a0-0000-7000-8000-000000000001", body, StringComparison.Ordinal);
        Assert.Contains("INC000042: VPN drops", body, StringComparison.Ordinal);

        var withNote = NotificationText.EmailBody(Sample(), new Uri("https://itsm.example.com/"), "Please restart.");
        Assert.Contains("Please restart.", withNote, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NotificationKind.AssignedToGroup, "INC000042 is waiting in the Network queue")]
    [InlineData(NotificationKind.Resolved, "INC000042 was resolved")]
    [InlineData(NotificationKind.Received, "Your request INC000042 was received")]
    public void Summaries_name_the_item(NotificationKind kind, string expected) =>
        Assert.Equal(expected, NotificationText.Summary(kind, new ItemFacts(Guid.NewGuid(), "INC000042", "x", Guid.NewGuid(), null, null), "Nina", "Network", publicNote: true));
}

public sealed class EmailOptionsTests
{
    private static NotificationsOptions Configured(Action<EmailOptions>? change = null)
    {
        var options = new NotificationsOptions
        {
            Email = new EmailOptions
            {
                Enabled = true,
                AppBaseUrl = new Uri("https://itsm.example.com"),
                From = "Noetrum <itsm@example.com>",
                Smtp = new SmtpSettings { Host = "smtp.example.com", Username = "itsm", Password = "secret" },
            },
        };
        change?.Invoke(options.Email);
        return options;
    }

    [Fact]
    public void Email_is_off_and_valid_by_default() => Assert.True(new NotificationsOptions().IsValid());

    [Fact]
    public void A_complete_configuration_is_valid() => Assert.True(Configured().IsValid());

    [Fact]
    public void Passwords_never_travel_unencrypted() => Assert.False(Configured(e => e.Smtp.Security = SmtpSecurity.None).IsValid());

    [Fact]
    public void A_local_relay_may_skip_encryption_without_a_password() =>
        Assert.True(Configured(e => { e.Smtp.Security = SmtpSecurity.None; e.Smtp.Username = null; e.Smtp.Password = null; }).IsValid());

    [Theory]
    [InlineData("http://itsm.example.com")]
    [InlineData("itsm.example.com")]
    public void Links_must_use_https(string url) =>
        Assert.False(Configured(e => e.AppBaseUrl = new Uri(url, UriKind.RelativeOrAbsolute)).IsValid());

    [Fact]
    public void Sender_and_host_are_required()
    {
        Assert.False(Configured(e => e.From = "not an address").IsValid());
        Assert.False(Configured(e => e.Smtp.Host = null).IsValid());
    }

    [Fact]
    public void Backoff_doubles_and_is_capped()
    {
        var email = new EmailOptions { RetryBaseDelay = TimeSpan.FromMinutes(1), RetryMaxDelay = TimeSpan.FromMinutes(5) };
        Assert.Equal(TimeSpan.FromMinutes(1), EmailDeliveryWorker.Backoff(1, email));
        Assert.Equal(TimeSpan.FromMinutes(4), EmailDeliveryWorker.Backoff(3, email));
        Assert.Equal(TimeSpan.FromMinutes(5), EmailDeliveryWorker.Backoff(10, email));
    }
}
