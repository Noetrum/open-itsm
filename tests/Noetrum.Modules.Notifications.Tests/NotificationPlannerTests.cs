using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Application.Words;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.Sla.Contracts;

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

    private static EventFacts Approval(string type, string status, Guid? actor, params Guid[] approvers) =>
        new(type, actor, [], null, null, Approval: new ApprovalFacts(status, approvers, Requester));

    [Fact]
    public void Approvers_hear_when_their_stage_opens_and_the_requester_when_it_ends()
    {
        var item = Item(assignee: Agent, group: Group);
        Assert.Equal([(Other, NotificationKind.ApprovalRequested)], People(NotificationPlanner.Plan(Approval(WorkItemEvents.ApprovalRequested, "Pending", Requester, Other), item)));

        // A decision that opens the next stage tells its approvers, never the person who decided.
        Assert.Equal([(Requester, NotificationKind.ApprovalRequested)], People(NotificationPlanner.Plan(Approval(WorkItemEvents.ApprovalDecided, "Pending", Other, Other, Requester), item)));
        Assert.Empty(NotificationPlanner.Plan(Approval(WorkItemEvents.ApprovalDecided, "Approved", Other), item).People);

        Assert.Equal([(Requester, NotificationKind.ApprovalCompleted), (Agent, NotificationKind.ApprovalCompleted)],
            People(NotificationPlanner.Plan(Approval(WorkItemEvents.ApprovalCompleted, "Rejected", Other), item)));
        Assert.Empty(NotificationPlanner.Plan(Approval(WorkItemEvents.ApprovalCompleted, "Cancelled", Requester), item).People);
        Assert.Empty(NotificationPlanner.Plan(Approval(WorkItemEvents.ApprovalCompleted, "Escalated", Other), item).People);

        // Reminders go to the waiting stage's approvers, and only while the approval is pending.
        Assert.Equal([(Other, NotificationKind.ApprovalReminder), (Agent, NotificationKind.ApprovalReminder)],
            People(NotificationPlanner.Plan(Approval(WorkItemEvents.ApprovalReminder, "Pending", null, Other, Agent), item)));
        Assert.Empty(NotificationPlanner.Plan(Approval(WorkItemEvents.ApprovalReminder, "Approved", null, Other), item).People);
    }

    private static readonly WatcherSnapshot Watcher = new(Other, ReadsInternal: false);

    private static EventFacts File(Guid actor, bool isPublic, bool withMessage = false) =>
        new(WorkItemEvents.AttachmentAdded, actor, [], null, null, File: new FileFacts(isPublic, withMessage));

    [Fact]
    public void Files_are_announced_like_notes_unless_an_email_brought_them()
    {
        var item = Item(assignee: Agent, group: Group);
        Assert.Equal([(Requester, NotificationKind.FileAdded), (Agent, NotificationKind.FileAdded)], People(NotificationPlanner.Plan(File(Other, isPublic: true), item)));
        Assert.Equal([(Agent, NotificationKind.FileAdded)], People(NotificationPlanner.Plan(File(Other, isPublic: false), item)));
        Assert.Equal(NotificationKind.FileAdded, NotificationPlanner.Plan(File(Requester, isPublic: true), Item(group: Group)).GroupKind);

        var emailed = NotificationPlanner.Plan(File(Requester, isPublic: true, withMessage: true), item, [Watcher]);
        Assert.Empty(emailed.People);
        Assert.Null(emailed.GroupKind);
    }

    [Fact]
    public void Watchers_hear_about_status_changes_and_what_they_may_see()
    {
        var item = Item(assignee: Agent);
        (Guid, NotificationKind)[] Watched(EventFacts evt, params WatcherSnapshot[] watchers) =>
            [.. People(NotificationPlanner.Plan(evt, item, watchers)).Where(p => p.Item2 == NotificationKind.Watching)];
        EventFacts Note(bool isPublic, Guid author) => Event(WorkItemEvents.NoteAdded, author, note: new NoteFacts(Guid.NewGuid(), isPublic, author, "Hello"));
        (Guid, NotificationKind)[] told = [(Other, NotificationKind.Watching)];

        Assert.Equal(told, Watched(Event(WorkItemEvents.StateChanged, Agent, category: "Active"), Watcher));
        Assert.Equal(told, Watched(Note(isPublic: true, Agent), Watcher));
        Assert.Equal(told, Watched(File(Agent, isPublic: true), Watcher));

        Assert.Empty(Watched(Note(isPublic: false, Agent), Watcher));
        Assert.Empty(Watched(File(Agent, isPublic: false), Watcher));
        Assert.Equal(told, Watched(Note(isPublic: false, Agent), Watcher with { ReadsInternal = true }));
        Assert.Equal(told, Watched(File(Agent, isPublic: false), Watcher with { ReadsInternal = true }));

        // Not about their own actions, twice, or other edits.
        Assert.Empty(Watched(Note(isPublic: true, Other), Watcher));
        Assert.Empty(Watched(Note(isPublic: true, Other), new WatcherSnapshot(Agent, true), new WatcherSnapshot(Requester, false)));
        Assert.Empty(Watched(Event(WorkItemEvents.Updated, Agent, changed: ["title"]), Watcher));
    }

    [Fact]
    public void Someone_made_a_watcher_is_told_but_the_other_watchers_arent()
    {
        var added = new EventFacts(WorkItemEvents.WatcherAdded, Agent, [], null, null, NewWatcherId: Other);
        Assert.Equal([(Other, NotificationKind.Watching)], People(NotificationPlanner.Plan(added, Item(), [new WatcherSnapshot(Requester, false), Watcher])));

        // They lost access before the event was handled.
        Assert.Empty(NotificationPlanner.Plan(added, Item(), []).People);
    }

    private static EventFacts Notify(params NotifyRecipient[] recipients) =>
        new(AutomationEvents.Notify, null, [], null, null, Automation: new AutomationNotice(recipients, "Please check the VPN.", "VPN watch"));

    [Fact]
    public void Automation_notifies_only_the_chosen_recipients()
    {
        Assert.Equal([(Requester, NotificationKind.Automation)], People(NotificationPlanner.Plan(Notify(NotifyRecipient.Requester), Item(assignee: Agent, group: Group))));
        Assert.Null(NotificationPlanner.Plan(Notify(NotifyRecipient.Requester), Item(group: Group)).GroupKind);

        var staff = NotificationPlanner.Plan(Notify(NotifyRecipient.Assignee, NotifyRecipient.AssignmentGroup), Item(assignee: Agent, group: Group));
        Assert.Equal([(Agent, NotificationKind.Automation)], People(staff));
        Assert.Equal(NotificationKind.Automation, staff.GroupKind);

        // Nobody to tell: no assignee and no group.
        var empty = NotificationPlanner.Plan(Notify(NotifyRecipient.Assignee, NotifyRecipient.AssignmentGroup), Item());
        Assert.Empty(empty.People);
        Assert.Null(empty.GroupKind);
    }

    [Fact]
    public void Automation_summaries_name_the_rule_on_one_line()
    {
        var summary = NotificationText.Summary(NotificationWords.English, NotificationKind.Automation, Item(), "Someone", null, publicNote: false, ruleName: "VPN\r\nwatch");
        Assert.Equal("VPN watch on INC000042", summary);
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
    public void Requesters_hear_about_their_request_not_about_its_fulfilment_tasks()
    {
        var task = Item(assignee: Agent) with { IsFulfilmentTask = true };

        Assert.Equal([(Agent, NotificationKind.AssignedToYou)], People(NotificationPlanner.Plan(Event(WorkItemEvents.Created, null), task)));
        Assert.Empty(NotificationPlanner.Plan(Event(WorkItemEvents.StateChanged, Agent, category: "Resolved"), task).People);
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
    public void A_live_chat_is_announced_once_when_it_ends_to_those_who_missed_something()
    {
        var message = new NoteFacts(Guid.NewGuid(), IsPublic: true, Requester, "Hello?", InChat: true);
        var during = NotificationPlanner.Plan(Event(WorkItemEvents.NoteAdded, Requester, note: message), Item(group: Group), [Watcher]);
        Assert.Empty(during.People);
        Assert.Null(during.GroupKind);

        static EventFacts Ended(bool requester, bool team) => Event(WorkItemEvents.ChatEnded, actor: null) with { Chat = new ChatFacts("Unanswered", requester, team) };
        Assert.Equal(NotificationKind.NoteAdded, NotificationPlanner.Plan(Ended(false, true), Item(group: Group)).GroupKind);
        Assert.Equal([(Agent, NotificationKind.NoteAdded)], People(NotificationPlanner.Plan(Ended(false, true), Item(assignee: Agent, group: Group))));
        Assert.Equal([(Requester, NotificationKind.Replied), (Other, NotificationKind.Watching)], People(NotificationPlanner.Plan(Ended(true, false), Item(assignee: Agent), [Watcher])));
        Assert.Empty(NotificationPlanner.Plan(Ended(false, false), Item(assignee: Agent)).People);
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

    [Theory]
    [InlineData(SlaEvents.Warning, NotificationKind.SlaWarning)]
    [InlineData(SlaEvents.Breached, NotificationKind.SlaBreached)]
    public void Sla_alerts_go_to_the_assignee_or_else_the_group_never_the_requester(string type, NotificationKind kind)
    {
        var assigned = NotificationPlanner.Plan(Event(type, actor: null), Item(assignee: Agent, group: Group));
        Assert.Equal([(Agent, kind)], People(assigned));
        Assert.Null(assigned.GroupKind);

        var queued = NotificationPlanner.Plan(Event(type, actor: null), Item(group: Group));
        Assert.Empty(queued.People);
        Assert.Equal(kind, queued.GroupKind);

        var nowhere = NotificationPlanner.Plan(Event(type, actor: null), Item());
        Assert.Empty(nowhere.People);
        Assert.Null(nowhere.GroupKind);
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
        var body = NotificationText.EmailBody(NotificationWords.English, Sample(), new Uri("https://itsm.example.com/"), fullNote: null);
        Assert.Contains("https://itsm.example.com/work-items/0190f0a0-0000-7000-8000-000000000001", body, StringComparison.Ordinal);
        Assert.Contains("INC000042: VPN drops", body, StringComparison.Ordinal);

        var withNote = NotificationText.EmailBody(NotificationWords.English, Sample(), new Uri("https://itsm.example.com/"), "Please restart.");
        Assert.Contains("Please restart.", withNote, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NotificationKind.AssignedToGroup, "INC000042 is waiting in the Network queue")]
    [InlineData(NotificationKind.Resolved, "INC000042 was resolved")]
    [InlineData(NotificationKind.Received, "Your request INC000042 was received")]
    public void Summaries_name_the_item(NotificationKind kind, string expected) =>
        Assert.Equal(expected, NotificationText.Summary(NotificationWords.English, kind, new ItemFacts(Guid.NewGuid(), "INC000042", "x", Guid.NewGuid(), null, null), "Nina", "Network", publicNote: true));

    [Theory]
    [InlineData(NotificationKind.SlaWarning, "Response", "INC000042 is close to its response target")]
    [InlineData(NotificationKind.SlaBreached, "Resolution", "INC000042 missed its resolution target")]
    [InlineData(NotificationKind.SlaBreached, "SomethingNew", "INC000042 missed its SLA target")]
    public void Sla_summaries_name_the_target(NotificationKind kind, string timer, string expected) =>
        Assert.Equal(expected, NotificationText.Summary(NotificationWords.English, kind, new ItemFacts(Guid.NewGuid(), "INC000042", "x", Guid.NewGuid(), null, null), "Someone", null, publicNote: false, timer));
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
