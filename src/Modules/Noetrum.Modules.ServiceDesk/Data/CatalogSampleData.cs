using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.Auditing;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>
/// A sample service catalog and a policy that asks the requester's manager. <see cref="SampleCatalogRequests"/> has the
/// requests made from it.
/// </summary>
internal sealed partial class CatalogSampleData(
    ServiceDeskDbContext db,
    TimeProvider timeProvider,
    ILogger<CatalogSampleData> logger) : ISampleDataLoader
{
    private const string ManagerPolicyKey = "manager_approval";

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

    // Before the work items, some of which are requests from it.
    public int Order => 28;

    // A catalog alone doesn't mean the database is in use; the work items loader checks for that.
    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => db.CatalogItems.AnyAsync(cancellationToken);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        using var actor = AuditActorScope.Begin(AuditActor.Automation(SampleDataSet.ActorName));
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

        foreach (var (sample, index) in Items.Select((s, i) => (s, i)))
        {
            db.CatalogItems.Add(new CatalogItem(OrderedIds.Next(now), sample.Key, now)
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
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        LogLoaded(logger, Items.Length);
    }

    [LoggerMessage(EventId = 4351, Level = LogLevel.Information, Message = "Loaded {Count} sample catalog items")]
    private static partial void LogLoaded(ILogger logger, int count);
}
