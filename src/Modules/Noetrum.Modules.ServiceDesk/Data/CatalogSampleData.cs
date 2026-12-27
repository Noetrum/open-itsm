using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.Auditing;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>
/// A sample service catalog, a policy that asks the requester's manager, and requests at every stage: one waiting for
/// that manager (sign in as <c>user</c> to follow it and as <c>manager</c> to decide it), others rejected, with their
/// tasks under way, or done.
/// </summary>
internal sealed partial class CatalogSampleData(
    ServiceDeskDbContext db,
    IServiceProvider services,
    TimeProvider timeProvider,
    ILogger<CatalogSampleData> logger) : ISampleDataLoader
{
    private const string ManagerPolicyKey = "manager_approval";
    private static readonly EventCause Cause = new(SampleDataSet.ActorName, 0);

    internal sealed record SampleCatalogItem(
        string Key, string Name, string Summary, string Category, string Icon, string Group, bool NeedsManager, bool Justify, CatalogQuestion[] Questions, string? Description = null)
    {
        /// <summary>What has to be done, and by which group if not the item's.</summary>
        public (string Title, string? Description, string? Group)[] Tasks { get; init; } = [];
    }

    internal static readonly SampleCatalogItem[] Items =
    [
        new("new_laptop", "New laptop", "A laptop for a new starter, or to replace an old one.", "hardware", "laptop", "service-desk", NeedsManager: true, Justify: true,
        [
            new("model", "Which model?", CatalogQuestionType.Choice, Required: true, Options: ["Standard 14\"", "Lightweight 13\"", "Performance 16\""]),
            new("performance_reason", "What do you need the extra performance for?", CatalogQuestionType.LongText, Required: true, ShowWhen: new("model", ["Performance 16\""])),
            new("accessories", "Accessories", CatalogQuestionType.MultiChoice, Options: ["Docking station", "Monitor", "Keyboard and mouse", "Headset"]),
            new("needed_by", "When do you need it?", CatalogQuestionType.Date, Help: "Allow ten working days for delivery."),
        ], "Delivered set up with the standard software. Return the old laptop to the Service Desk within a week.")
        {
            Tasks =
            [
                ("Order the laptop", "Take one from stock if the model is there; otherwise order it and add the delivery date as a note.", null),
                ("Set it up", "Standard image, disk encryption, the person's software. Add it to the CMDB.", null),
                ("Hand it over", "Agree a time, check sign-in and VPN together, and take the old laptop back.", null),
            ],
        },
        new("application_access", "Access to an application", "Get access to a business application, or change what you can do in it.", "access", "key", "applications", NeedsManager: true, Justify: true,
        [
            new("application", "Which application?", CatalogQuestionType.Choice, Required: true, Options: ["Payroll", "Finance reporting", "Website CMS", "Other"]),
            new("other_application", "Name the application", CatalogQuestionType.Text, Required: true, ShowWhen: new("application", ["Other"])),
            new("temporary", "Is it temporary?", CatalogQuestionType.YesNo),
            new("until", "Until when?", CatalogQuestionType.Date, Required: true, ShowWhen: new("temporary", ["true"])),
        ])
        {
            Tasks =
            [
                ("Check for a free licence", "Order one if none is free.", "service-desk"),
                ("Give access", "Use the role that fits the reason given, nothing broader. Set the end date if it's temporary.", null),
            ],
        },
        new("software_install", "Install software", "Software from the approved list, installed on your laptop.", "software", "package", "service-desk", NeedsManager: false, Justify: false,
        [
            new("software", "Which software?", CatalogQuestionType.Text, Required: true),
            new("computer", "On which computer?", CatalogQuestionType.Text, Help: "The name on the sticker, such as lt-1234. Leave empty for your own laptop."),
        ]),
        new("shared_mailbox", "Shared mailbox", "A mailbox several people read, such as events@.", "access", "mail", "service-desk", NeedsManager: false, Justify: false,
        [
            new("address", "Address", CatalogQuestionType.Text, Required: true),
            new("owner", "Who owns it?", CatalogQuestionType.Person, Required: true, Help: "The owner decides who gets access."),
            new("members", "How many people will use it?", CatalogQuestionType.WholeNumber),
        ])
        {
            Tasks = [("Create the mailbox", null, null), ("Give the owner access", "Show them how to add the others.", null)],
        },
        new("desk_move", "Move desk", "Move your equipment to another desk.", "workplace", "building", "service-desk", NeedsManager: false, Justify: false,
        [
            new("from_desk", "From desk", CatalogQuestionType.Text, Required: true),
            new("to_desk", "To desk", CatalogQuestionType.Text, Required: true),
            new("move_on", "Move on", CatalogQuestionType.Date, Required: true),
        ]),
        new("new_starter", "New starter", "Everything a new colleague needs on their first day.", "access", "person", "service-desk", NeedsManager: true, Justify: false,
        [
            new("full_name", "Their full name", CatalogQuestionType.Text, Required: true),
            new("starts_on", "First day", CatalogQuestionType.Date, Required: true, Help: "Allow ten working days."),
            new("department", "Department", CatalogQuestionType.Choice, Required: true, Options: ["Finance", "Sales", "Operations", "IT"]),
            new("equipment", "Equipment", CatalogQuestionType.MultiChoice, Options: ["Laptop", "Mobile phone", "Headset", "Second monitor"]),
            new("applications", "Which applications do they need?", CatalogQuestionType.LongText),
        ], "One request for the account, equipment and applications. Your own manager approves it.")
        {
            Tasks =
            [
                ("Create the account", "Account, mailbox and the department's groups.", null),
                ("Prepare the equipment", "As chosen in the request; laptop with the standard image.", null),
                ("Give access to applications", null, "applications"),
                ("Welcome call", "Half an hour on the first day: sign-in, VPN, where to get help.", null),
            ],
        },
        new("leaver", "Someone is leaving", "Close accounts and collect equipment when someone leaves.", "access", "person", "service-desk", NeedsManager: false, Justify: false,
        [
            new("who", "Who is leaving?", CatalogQuestionType.Person, Required: true),
            new("last_day", "Last day", CatalogQuestionType.Date, Required: true),
            new("forward_mail", "Forward their email to someone?", CatalogQuestionType.YesNo),
            new("forward_to", "To whom?", CatalogQuestionType.Person, Required: true, ShowWhen: new("forward_mail", ["true"])),
        ])
        {
            Tasks =
            [
                ("Disable the account", "At the end of the last day, not before.", null),
                ("Remove application access", null, "applications"),
                ("Collect the equipment", "Wipe it and put it back in stock in the CMDB.", null),
            ],
        },
        new("mobile_phone", "Mobile phone", "A company phone with a data plan.", "hardware", "phone", "service-desk", NeedsManager: true, Justify: true,
        [
            new("plan", "Data plan", CatalogQuestionType.Choice, Required: true, Options: ["10 GB", "50 GB", "Unlimited"]),
            new("abroad", "Do you travel outside the EU?", CatalogQuestionType.YesNo),
        ])
        {
            Tasks = [("Order the phone and SIM", null, null), ("Enrol it and hand it over", null, null)],
        },
        new("external_vpn", "Remote access for an external person", "Time-limited VPN access for a supplier or auditor.", "access", "network", "network", NeedsManager: true, Justify: true,
        [
            new("external_name", "Their name and company", CatalogQuestionType.Text, Required: true),
            new("systems", "Which systems do they need to reach?", CatalogQuestionType.LongText, Required: true),
            new("until", "Until when?", CatalogQuestionType.Date, Required: true, Help: "At most three months."),
        ])
        {
            Tasks = [("Create the external account", "With the end date from the request.", "service-desk"), ("Open the firewall for the systems listed", null, null)],
        },
        new("guest_wifi", "Guest Wi-Fi", "Wi-Fi codes for visitors.", "workplace", "network", "service-desk", NeedsManager: false, Justify: false,
        [
            new("visit_on", "Date of the visit", CatalogQuestionType.Date, Required: true),
            new("visitors", "How many visitors?", CatalogQuestionType.WholeNumber, Required: true),
        ]),
    ];

    // After the other work items, so their numbers stay in order.
    public int Order => 35;

    // A catalog alone doesn't mean the database is in use; the work items loader checks for that.
    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => db.CatalogItems.AnyAsync(cancellationToken);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        using var actor = AuditActorScope.Begin(AuditActor.Automation(Cause.AutomationRule));
        var now = timeProvider.GetUtcNow();

        // An administrator may already have made a policy with this key: use it rather than replace it.
        var policy = await db.ApprovalPolicies.SingleOrDefaultAsync(p => p.Key == ManagerPolicyKey && p.CoreTypeKey == ApprovalGate.ServiceRequest, cancellationToken);
        if (policy is null)
        {
            policy = new ApprovalPolicy(OrderedIds.Next(now), ManagerPolicyKey, "Manager approval", ApprovalGate.ServiceRequest, changeType: null, now)
            {
                Description = "The manager of the person the request is for approves it.",
                Stages = [new("manager", "Manager approval", ApproverSource.RequesterManager)],
            };
            db.ApprovalPolicies.Add(policy);
        }

        var items = new Dictionary<string, CatalogItem>(StringComparer.Ordinal);
        foreach (var (sample, index) in Items.Select((s, i) => (s, i)))
        {
            var item = new CatalogItem(OrderedIds.Next(now), sample.Key, now)
            {
                Name = sample.Name,
                Summary = sample.Summary,
                Description = sample.Description,
                Category = sample.Category,
                Icon = sample.Icon,
                TypeKey = ApprovalGate.ServiceRequest,
                AssignmentGroupId = data.Get(SampleDataSet.Kinds.Group, sample.Group),
                ApprovalPolicyId = sample.NeedsManager ? policy.Id : null,
                RequiresJustification = sample.Justify,
                Questions = [.. sample.Questions.Select(CatalogForm.Normalize)],
                Tasks = [.. sample.Tasks.Select(t => new CatalogTask(t.Title, t.Description, t.Group is null ? null : data.Get(SampleDataSet.Kinds.Group, t.Group)))],
                Order = index * 10,
            };
            db.CatalogItems.Add(item);
            items.Add(item.Key, item);
        }

        await db.SaveChangesAsync(cancellationToken);
        await LoadRequestsAsync(items, policy, data, cancellationToken);
        LogLoaded(logger, items.Count);
    }

    /// <param name="Verdict">Null leaves it waiting, or for items that need no approval.</param>
    /// <param name="TasksDone">How many of its tasks are finished.</param>
    private sealed record SampleRequest(
        string Key, string Item, string Requester, int DaysAgo, string? Justification, (string Key, JsonNode Value, string Text)[] Answers,
        ApprovalVerdict? Verdict = null, string? Comment = null, int TasksDone = 0);

    private static SampleRequest[] Requests(SampleDataSet data)
    {
        (string, JsonNode, string) Day(string key, int days)
        {
            var day = DateOnly.FromDateTime(data.Now.UtcDateTime).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return (key, day, day);
        }

        return
        [
            new("events-mailbox", "shared_mailbox", "mei", 9, null, [("address", "events@noetrum.test", "events@noetrum.test"), ("owner", "Mei Tanaka", "Mei Tanaka"), ("members", 4, "4")], TasksDone: 2),
            new("new-starter-finance", "new_starter", "priya", 7, null,
                [("full_name", "Clara Nilsson", "Clara Nilsson"), Day("starts_on", 6), ("department", "Finance", "Finance"),
                    ("equipment", new JsonArray("Laptop", "Headset"), "Laptop, Headset"), ("applications", "Payroll (read only) and Finance reporting.", "Payroll (read only) and Finance reporting.")],
                ApprovalVerdict.Approved, TasksDone: 2),
            new("phone-unlimited", "mobile_phone", "daniel", 5, "I'd like to work from the train.", [("plan", "Unlimited", "Unlimited"), ("abroad", false, "No")],
                ApprovalVerdict.Rejected, "Your laptop can already use the tethering plan. Let's talk about it if that isn't enough."),
            new("laptop-sofia", "new_laptop", "sofia", 3, "My laptop is five years old and no longer runs the reporting tool.",
                [("model", "Standard 14\"", "Standard 14\""), ("accessories", new JsonArray("Docking station"), "Docking station"), Day("needed_by", 12)], ApprovalVerdict.Approved),
            new("auditor-vpn", "external_vpn", "james", 2, "Year-end audit.",
                [("external_name", "Robin Meyer, Meyer Audit", "Robin Meyer, Meyer Audit"), ("systems", "Finance reporting, read only.", "Finance reporting, read only."), Day("until", 40)], ApprovalVerdict.Approved, TasksDone: 1),
            new("finance-reporting-access", "application_access", "user", 1, "Covering month-end reporting while a colleague is away.",
                [("application", "Finance reporting", "Finance reporting"), ("temporary", false, "No")]),
            new("board-visitors", "guest_wifi", "tom", 0, null, [Day("visit_on", 2), ("visitors", 8, "8")]),
        ];
    }

    private async Task LoadRequestsAsync(Dictionary<string, CatalogItem> items, ApprovalPolicy policy, SampleDataSet data, CancellationToken cancellationToken)
    {
        // As in ServiceDeskSampleData: the real services, on a clock set to when each thing happened.
        var clock = new SampleClock(data.Now);
        var workItems = ActivatorUtilities.CreateInstance<WorkItemService>(services, clock);
        var automation = new WorkItemAutomation(db, workItems, services.GetRequiredService<ILogger<WorkItemAutomation>>());
        var fulfilment = ActivatorUtilities.CreateInstance<FulfilmentService>(services, clock, workItems);
        var agent = data.Get(SampleDataSet.Kinds.Person, "agent").ToString();

        foreach (var sample in Requests(data))
        {
            clock.MoveTo(data.Now.AddDays(-sample.DaysAgo).AddHours(-3));
            var item = items[sample.Item];
            var id = await SubmitAsync(workItems, item, sample, item.ApprovalPolicyId is null ? null : policy, data, cancellationToken);
            data.Add(SampleDataSet.Kinds.WorkItem, sample.Key, id);
            if (sample.Verdict is { } verdict)
            {
                clock.Advance(TimeSpan.FromHours(2));
                await DecideAsync(id, verdict, sample.Comment, clock.GetUtcNow(), cancellationToken);
            }

            if (sample.Verdict == ApprovalVerdict.Rejected)
            {
                await UpdateAsync(automation, id, new JsonObject { ["status"] = "closed", ["resolutionCode"] = "rejected", ["resolutionNotes"] = "The manager didn't approve it." }, cancellationToken);
            }

            await fulfilment.AdvanceAsync(id, cancellationToken);
            for (var done = 0; done < sample.TasksDone; done++)
            {
                clock.Advance(TimeSpan.FromHours(6));
                var task = await db.FulfilmentSteps.AsNoTracking().Where(s => s.WorkItemId == id && s.TaskId != null).OrderByDescending(s => s.Position)
                    .Join(db.WorkItems, s => s.TaskId, w => w.Id, (_, w) => new { w.Id, w.AssignmentGroupId }).FirstAsync(cancellationToken);

                // The agent isn't in the Network team, whose tasks stay unassigned.
                var patch = new JsonObject { ["status"] = "resolved" };
                if (task.AssignmentGroupId != data.Get(SampleDataSet.Kinds.Group, "network"))
                {
                    patch["assigneeId"] = agent;
                }

                await UpdateAsync(automation, task.Id, patch, cancellationToken);
                await fulfilment.AdvanceAsync(id, cancellationToken);
            }

            if (sample.TasksDone > 0)
            {
                var finished = sample.TasksDone == item.Tasks.Count;
                await UpdateAsync(automation, id, finished
                    ? new JsonObject { ["status"] = "resolved", ["resolutionCode"] = "fulfilled", ["resolutionNotes"] = "Everything is set up." }
                    : new JsonObject { ["status"] = "in_progress" }, cancellationToken);
            }
        }
    }

    private static async Task<Guid> SubmitAsync(WorkItemService workItems, CatalogItem item, SampleRequest sample, ApprovalPolicy? policy, SampleDataSet data, CancellationToken cancellationToken)
    {
        var requester = data.Get(SampleDataSet.Kinds.Person, sample.Requester);
        List<CatalogAnswer> answers = [.. sample.Answers.Select(a =>
        {
            var question = item.Questions.Single(q => q.Key == a.Key);
            return new CatalogAnswer(a.Key, question.Label, question.Type, a.Value, a.Text);
        })];
        var created = await workItems.CreateCoreAsync(
            new WorkItemService.NewWorkItem(item.TypeKey, item.Name, Description: null, item.Priority, requester, requester, item.AssignmentGroupId, AssigneeId: null, Ext: null)
            {
                Itil = sample.Justification is null ? null : new JsonObject { ["businessJustification"] = sample.Justification },
                DefaultChannel = "portal",
                Catalog = new WorkItemService.NewCatalogRequest(item, answers, policy),
            },
            [], Cause, cancellationToken);
        SampleDataSet.Check(sample.Key, created.Error?.Errors);
        return created.Value!.Item.Id;
    }

    private async Task DecideAsync(Guid id, ApprovalVerdict verdict, string? comment, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var approval = await db.Approvals.SingleAsync(a => a.WorkItemId == id, cancellationToken);
        var approver = await db.ApprovalApprovers.Where(a => a.ApprovalId == approval.Id).Select(a => a.PersonId).FirstAsync(cancellationToken);
        db.ApprovalDecisions.Add(new ApprovalDecision(OrderedIds.Next(at), approval.Id, approval.CurrentStage, approver, verdict, comment, at));
        approval.Apply(verdict, at);
        db.EnqueueEvent(WorkItemEvents.ApprovalCompleted,
            new WorkItemEvents.ApprovalPayload(id, approval.Id, ApprovalGate.ServiceRequest, approval.Status.ToString(), approval.CurrentStage, [], approver, approval.RequestedById), at);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task UpdateAsync(WorkItemAutomation automation, Guid id, JsonObject patch, CancellationToken cancellationToken)
    {
        var updated = await automation.UpdateAsync(id, patch, Cause, cancellationToken);
        if (!updated.Succeeded)
        {
            throw new InvalidOperationException($"Sample work item {id} couldn't be updated with {patch.ToJsonString()}: {string.Join(" ", updated.Errors)}");
        }
    }

    [LoggerMessage(EventId = 4351, Level = LogLevel.Information, Message = "Loaded {Count} sample catalog items")]
    private static partial void LogLoaded(ILogger logger, int count);
}
