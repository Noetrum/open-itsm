using System.Globalization;
using System.Text.Json.Nodes;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.ServiceDesk.Data;

internal enum SampleRequestOutcome
{
    /// <summary>Approved if it needs that, then fulfilled as far as time allows.</summary>
    Fulfilled,
    Rejected,

    /// <summary>Its manager hasn't decided yet.</summary>
    Waiting,
}

/// <param name="Item">The catalog item's key.</param>
internal sealed record SampleCatalogRequest(string Key, string Item, string Requester, DateTimeOffset Submitted, JsonObject Answers)
{
    public string? Justification { get; init; }

    /// <summary>Whom it's for, when that isn't the requester.</summary>
    public string? For { get; init; }

    public SampleRequestOutcome Outcome { get; init; }

    /// <summary>The manager's comment; required when rejected.</summary>
    public string? Comment { get; init; }

    /// <summary>Working hours each fulfilment task takes, or the request itself when it has none.</summary>
    public double TaskHours { get; init; } = 6;

    public string Done { get; init; } = "Everything is set up.";
}

/// <summary>Sample requests from the service catalog, at every stage.</summary>
internal static class SampleCatalogRequests
{
    public static IReadOnlyList<SampleCatalogRequest> All(SampleDataSet data)
    {
        // Dates in answers count from the day of the request.
        SampleCatalogRequest Request(string key, string item, string requester, int daysAgo, double hour, Func<Func<int, string>, JsonObject> answers)
        {
            var submitted = SampleHours.Workday(data, -daysAgo, hour);
            return new(key, item, requester, submitted, answers(days => submitted.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }

        SampleCatalogRequest Laptop(string key, string requester, int daysAgo, double hour, string model, string why, params string[] accessories) =>
            Request(key, "new_laptop", requester, daysAgo, hour, day =>
            {
                var answers = new JsonObject { ["model"] = model, ["accessories"] = List(accessories), ["needed_by"] = day(14) };
                return model.StartsWith("Performance", StringComparison.Ordinal) ? answers.With("performance_reason", why) : answers;
            }) with
            { Justification = why, TaskHours = 14 };

        SampleCatalogRequest Access(string key, string requester, int daysAgo, double hour, string application, string why, int? untilDays = null, string? other = null) =>
            Request(key, "application_access", requester, daysAgo, hour, day =>
            {
                var answers = new JsonObject { ["application"] = application, ["temporary"] = untilDays is not null };
                if (other is not null)
                {
                    answers["other_application"] = other;
                }

                return untilDays is { } until ? answers.With("until", day(until)) : answers;
            }) with
            { Justification = why };

        SampleCatalogRequest Software(string key, string requester, int daysAgo, double hour, string software, string? computer = null) =>
            Request(key, "software_install", requester, daysAgo, hour, _ => new() { ["software"] = software, ["computer"] = computer }) with { TaskHours = 4, Done = "Installed from the software centre and started once to check." };

        SampleCatalogRequest Starter(string key, string requester, int daysAgo, string name, string department, int startsIn, string applications, params string[] equipment) =>
            Request(key, "new_starter", requester, daysAgo, 10, day => new()
            {
                ["full_name"] = name,
                ["starts_on"] = day(startsIn),
                ["department"] = department,
                ["equipment"] = List(equipment),
                ["applications"] = applications,
            }) with
            { TaskHours = 9, Done = "Ready for the first day; the welcome call went well." };

        SampleCatalogRequest Desk(string key, string requester, int daysAgo, string from, string to) =>
            Request(key, "desk_move", requester, daysAgo, 11, day => new() { ["from_desk"] = from, ["to_desk"] = to, ["move_on"] = day(3) }) with { TaskHours = 20, Done = "Moved and tested, phone included." };

        SampleCatalogRequest Guests(string key, string requester, int daysAgo, double hour, int visitors, int visitIn = 2) =>
            Request(key, "guest_wifi", requester, daysAgo, hour, day => new() { ["visit_on"] = day(visitIn), ["visitors"] = (long)visitors }) with { TaskHours = 2, Done = "Codes sent by email; they work for one day." };

        SampleCatalogRequest Mobile(string key, string requester, int daysAgo, string plan, bool abroad, string why) =>
            Request(key, "mobile_phone", requester, daysAgo, 14, _ => new() { ["plan"] = plan, ["abroad"] = abroad }) with { Justification = why, TaskHours = 12 };

        SampleCatalogRequest Mailbox(string key, string requester, int daysAgo, string address, string owner, int members) =>
            Request(key, "shared_mailbox", requester, daysAgo, 9, _ => new() { ["address"] = address, ["owner"] = owner, ["members"] = (long)members }) with { TaskHours = 3 };

        SampleCatalogRequest External(string key, string requester, int daysAgo, string name, string systems, int untilDays, string why) =>
            Request(key, "external_vpn", requester, daysAgo, 13, day => new() { ["external_name"] = name, ["systems"] = systems, ["until"] = day(untilDays) }) with { Justification = why };

        SampleCatalogRequest Leaver(string key, string requester, int daysAgo, string who, int lastDayIn, string? forwardTo) =>
            Request(key, "leaver", requester, daysAgo, 15, day =>
            {
                var answers = new JsonObject { ["who"] = who, ["last_day"] = day(lastDayIn), ["forward_mail"] = forwardTo is not null };
                return forwardTo is null ? answers : answers.With("forward_to", forwardTo);
            }) with
            { Done = "Accounts closed and equipment back in stock." };

        return
        [
            Laptop("laptop-olivia", "olivia", 86, 9, "Lightweight 13\"", "I travel between London and Leeds every week."),
            Access("access-noah-finance", "noah", 85, 10, "Finance reporting", "I prepare the monthly cost report from now on."),
            Guests("guests-board", "manager", 83, 14, 12),
            Starter("starter-anna", "hannah", 82, "Anna Lindqvist", "Sales", 14, "CRM.", "Laptop", "Mobile phone", "Headset"),
            Software("software-emma", "emma", 80, 11, "Diagram editor"),
            Desk("desk-lucia", "lucia", 78, "3.02", "3.07"),
            Mobile("phone-emma", "emma", 77, "10 GB", abroad: false, "I'm on call for the warehouse every other week."),
            Laptop("laptop-pedro", "pedro", 75, 13, "Performance 16\"", "3D drawings of the bridge project need a graphics card.", "Monitor"),
            Mailbox("mailbox-tenders", "olivia", 73, "tenders@noetrum.test", "Diego Santos", 3),
            Access("access-aisha-cms", "aisha", 71, 9, "Website CMS", "I'll publish customer stories myself.") with
                { Outcome = SampleRequestOutcome.Rejected, Comment = "Please send stories to Mei, who checks them before they go online." },
            Software("software-samuel", "samuel", 70, 10, "Drawing viewer"),
            Leaver("leaver-paul", "tom", 69, "Paul Ashton", 4, "Mila Horvat"),
            External("vpn-lift", "ben", 66, "Dana Cole, LiftCare", "The lift controller in the London office.", 14, "The supplier repairs the lift control remotely."),
            Guests("guests-school", "mila", 64, 9, 25, visitIn: 5),
            Laptop("laptop-henrik", "henrik", 47, 10, "Standard 14\"", "Replaces the one that had coffee over it.", "Docking station", "Keyboard and mouse"),
            Access("access-diego-payroll", "diego", 60, 13, "Payroll", "To see what overtime costs per project.") with
                { Outcome = SampleRequestOutcome.Rejected, Comment = "Payroll shows salaries. Ask finance for a summary per project instead." },
            Starter("starter-peter", "olivia", 58, "Peter Novotny", "Operations", 12, "Intranet only.", "Laptop"),
            Mobile("phone-kwame", "kwame", 57, "50 GB", abroad: true, "I visit customers outside the EU four times a year."),
            Software("software-fatima", "fatima", 55, 9, "Statistics add-in for spreadsheets"),
            Desk("desk-noah", "noah", 53, "2.10", "2.16"),
            Mailbox("mailbox-leeds", "zoe", 52, "leeds@noetrum.test", "Zoe Laurent", 2),
            Access("access-emma-other", "emma", 50, 14, "Other", "Planning lorries for the warehouse.", other: "Route planner"),
            Guests("guests-auditors", "sofia", 49, 13, 3),
            Laptop("laptop-anika", "anika", 46, 9, "Lightweight 13\"", "Mine is six years old and its battery can't be replaced."),
            External("vpn-hr-vendor", "olivia", 59, "Marta Kowal, PeopleSoftware", "HR system, application server only.", 30, "The vendor installs the 8.3 release with us."),
            Software("software-lucas", "lucas", 42, 10, "PDF editor"),
            Starter("starter-irene", "priya", 40, "Irene Costa", "Finance", 15, "Payroll (read only).", "Laptop", "Second monitor"),
            Leaver("leaver-joan", "hannah", 38, "Joan Peters", 6, forwardTo: null),
            Mobile("phone-zoe", "zoe", 37, "Unlimited", abroad: false, "Hotspot for the Leeds building site.") with { Comment = "Fine until the site has its own line." },
            Access("access-mila-cms", "mila", 35, 11, "Website CMS", "Keeping the project pages up to date.", untilDays: 60),
            Guests("guests-interviews", "hannah", 34, 9, 6),
            Desk("desk-anika", "anika", 32, "2.20", "3.15"),
            Laptop("laptop-samuel", "samuel", 31, 14, "Performance 16\"", "Opening point clouds of building sites.", "Docking station", "Monitor") with
                { Outcome = SampleRequestOutcome.Rejected, Comment = "Please use the shared workstation in Leeds first. We'll look at it again in the new year." },
            Mailbox("mailbox-careers", "noah", 29, "careers@noetrum.test", "Olivia Grant", 5),
            Software("software-diego", "diego", 28, 13, "Barcode label printer driver", "lt-0118"),
            Access("access-lucia-finance", "lucia", 27, 10, "Finance reporting", "Checking commission before it is paid."),
            External("vpn-scada", "samuel", 25, "Ivo Brandt, SiteSense", "Sensor data share on the Leeds file server, read only.", 60, "The sensor supplier checks the measurements."),
            Starter("starter-theo", "tom", 23, "Theo Marsh", "Operations", 14, "Drawing viewer.", "Laptop", "Mobile phone"),
            Guests("guests-supplier", "diego", 22, 15, 4),
            Laptop("laptop-lucia", "lucia", 21, 9, "Standard 14\"", "Mine came back from repair twice.", "Headset"),
            Software("software-kwame", "kwame", 19, 10, "Presentation remote"),
            Access("access-sofia-cover", "priya", 17, 9, "Finance reporting", "Sofia covers the forecast while a colleague is on leave.", untilDays: 30) with { For = "sofia" },
            Mobile("phone-pedro", "pedro", 16, "10 GB", abroad: false, "Site visits start next month."),
            Desk("desk-james", "james", 15, "2.04", "2.09"),
            Leaver("leaver-ola", "olivia", 13, "Ola Berg", 7, "Emma Clarke"),
            Software("software-ingrid", "ingrid", 12, 14, "Photo editor"),
            Guests("guests-training", "emma", 11, 10, 14),
            Laptop("laptop-fatima", "fatima", 10, 11, "Standard 14\"", "The current one is out of warranty.", "Docking station"),
            Mailbox("events-mailbox", "mei", 9, "events@noetrum.test", "Mei Tanaka", 4),
            Starter("new-starter-finance", "priya", 7, "Clara Nilsson", "Finance", 13, "Payroll (read only) and Finance reporting.", "Laptop", "Headset"),
            External("vpn-pentest", "lead", 6, "Yasmin Reza, Redline Security", "Everything reachable from outside, as agreed in the contract.", 21, "The yearly security test."),
            Mobile("phone-unlimited", "daniel", 5, "Unlimited", abroad: false, "I'd like to work from the train.") with
                { Outcome = SampleRequestOutcome.Rejected, Comment = "Your laptop can already use the tethering plan. Let's talk about it if that isn't enough." },
            Software("software-user", "user", 4, 9, "Spreadsheet add-in for reporting"),
            Laptop("laptop-sofia", "sofia", 3, 9, "Standard 14\"", "My laptop is five years old and no longer runs the reporting tool.", "Docking station"),
            Desk("desk-mei", "mei", 3, "2.11", "2.18"),
            External("auditor-vpn", "james", 2, "Robin Meyer, Meyer Audit", "Finance reporting, read only.", 40, "Year-end audit."),
            Access("access-emma-payroll", "emma", 2, 14, "Payroll", "Entering overtime for the warehouse.") with { Outcome = SampleRequestOutcome.Waiting },
            Access("finance-reporting-access", "user", 1, 9, "Finance reporting", "Covering month-end reporting while a colleague is away.") with { Outcome = SampleRequestOutcome.Waiting },
            Laptop("laptop-noah", "noah", 1, 10, "Lightweight 13\"", "Mine is too heavy to take to the branches.") with { Outcome = SampleRequestOutcome.Waiting },
            Software("software-zoe", "zoe", 1, 13, "Drawing viewer"),
            Guests("board-visitors", "tom", 0, 0, 8, visitIn: 4) with { Submitted = data.Now.AddHours(-3) },
        ];
    }

    private static JsonArray? List(string[] values) => values.Length == 0 ? null : new JsonArray([.. values.Select(v => (JsonNode)v)]);
}
