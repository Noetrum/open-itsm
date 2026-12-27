using System.Text.Json.Nodes;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>Sample problems: the causes behind incidents, some fixed by a change, some known errors with a workaround.</summary>
internal static class SampleProblems
{
    /// <param name="RootCause">Null while it's being looked for.</param>
    /// <param name="AnalysedAfter">Working hours until the cause and workaround are written down.</param>
    private sealed record Problem(
        string Key, DateTimeOffset Raised, int Priority, string Group, string Requester, string Assignee, string Category, string? Subcategory, string Affects,
        string Title, string Description, string? RootCause, string? Workaround, double AnalysedAfter = 8)
    {
        /// <summary>When and how it was resolved, if it is.</summary>
        public (DateTimeOffset At, string Code, string Notes)? Resolved { get; init; }
    }

    public static IEnumerable<SampleTicket> All(SampleDataSet data)
    {
        DateTimeOffset Day(int days, double hour) => SampleHours.NextWorkday(data, days, hour);
        Problem[] problems =
        [
            new("sso-memory-problem", Day(-63, 10), 2, "applications", "elena", "elena", "software", "performance", "app-idp", "Sign-in service runs out of memory",
                "Both sign-in servers ran out of memory within minutes of each other.", "Sessions of a monitoring check were never ended and filled the memory over four weeks.", "Restart one server at a time before memory passes 90%.")
                { Resolved = (Day(-55, 15), "root_cause_fixed", "The check now signs out, and an alert warns at 80% memory.") },
            new("certificate-problem", Day(-61, 9), 3, "applications", "chloe", "chloe", "software", "application_error", "cert-website", "Certificates expire without anyone noticing",
                "Two certificates expired before anyone renewed them: payroll first, then the website.", "Renewal dates are only in one person's calendar.", "Check the certificates in the CMDB for expiry dates every Monday.", 40),
            new("portal-db-problem", Day(-37, 9), 2, "server-team", "raj", "raj", "software", "performance", "db-portal", "Customer portal runs out of database connections",
                "The portal went down when its database refused new connections.", "The database version leaks connections when a query is cancelled; fixed in version 17.", "Restart the portal when more than 180 connections are open.")
                { Resolved = (Day(-14, 11), "change_raised", "PostgreSQL 17 is in production and connections stay below 40.") },
            new("printer-problem", Day(-3, 9), 4, "service-desk", "grace", "ella", "hardware", "printer", "svc-print", "Second-floor printer jams again and again",
                "Third jam in two weeks on the same printer.", RootCause: null, Workaround: null),
            new("disk-growth-problem", Day(-16, 9), 3, "server-team", "raj", "viktor", "software", "performance", "srv-file-01", "Storage fills up without a warning",
                "The team share and the backup volume both filled up within a week.", "Disk alerts were only set for the system volumes, and video files are kept on the team share.", "Check free space every Monday; ask teams to move videos to the archive.", 20),
            new("crm-problem", Day(-20, 14), 2, "applications", "agent", "agent", "software", "application_error", "app-crm", "CRM sessions expire right after sign-in",
                "The whole sales team lost their sessions at once, twice this month.", "The vendor's release 2026.3 rejects session cookies written by the previous release.", "Sign in from a private window, or clear the cookies for crm.noetrum.test.", 5)
                { Resolved = (Day(-11, 10), "root_cause_fixed", "Fixed by the vendor in 2026.3.1, installed by the linked change.") },
            new("wifi-problem", Day(-10, 10), 3, "network", "marek", "yuki", "network", "wifi", "sw-office-01", "Office Wi-Fi drops when the second floor is busy",
                "Several people report drops and stuttering calls around the kitchen and reception.", "The second-floor switch can't give the access points full power when all ports are in use.", "Use the wired network for important calls.", 12),
            new("vpn-problem", Day(-7, 10), 2, "network", "lead", "marek", "network", "vpn", "vpn-gw-01", "Recurring VPN gateway overload",
                "The VPN gateway runs out of capacity on busy mornings, causing outages and drop-outs.", "vpn-gw-01 is sized for 200 concurrent users; more than 350 now connect on busy mornings.",
                "Reconnect when the client drops; staff in the office can use the wired network instead.", 3),
            new("website-pool-problem", data.Now.AddHours(-95), 3, "applications", "agent", "agent", "software", "performance", "app-cms", "Website stops when many pages are edited at once",
                "The website returned errors while the marketing team published a campaign.", "Each publish keeps a worker busy for up to a minute, and the pool had only ten.", "Publish large campaigns after 18:00.", 3),
            new("payroll-problem", Day(-8, 11), 2, "applications", "elena", "agent", "software", "performance", "app-payroll", "Payroll slows down near month-end",
                "Payroll gets slower every month as the pay run approaches.", "Release 12.4 reads the whole pay history for each employee; 12.5 reads only the current year.", "Close the history tab before opening the next employee.", 16),
            new("laptop-dock-problem", Day(-42, 13), 4, "service-desk", "grace", "omar", "hardware", "laptop", "laptop:daniel", "Laptops lose their screens after sleep",
                "Six people lost their external screens after closing the lid.", "Firmware of the docking stations before 1.42.", "Unplug the dock and plug it in again.", 10)
                { Resolved = (Day(-30, 10), "workaround_accepted", "New docks have the fixed firmware; old ones are replaced as they come in.") },
            new("backup-window-problem", Day(-32, 9), 4, "server-team", "raj", "nina", "software", "performance", "app-backup", "HR backup sometimes runs into office hours",
                "One backup of the HR database took nine hours instead of 40 minutes.", RootCause: null, Workaround: null)
                { Resolved = (Day(-15, 14), "not_reproducible", "Not seen again in two weeks of logging. Reopen it if it returns.") },
        ];
        return problems.Select(p => ToTicket(data, p));
    }

    private static SampleTicket ToTicket(SampleDataSet data, Problem p)
    {
        List<SampleStep> steps = [new SampleEdit(SampleHours.AddWorking(p.Raised, 1), SampleFields.Start(data, p.Assignee))];
        if (p.RootCause is not null)
        {
            steps.Add(new SampleEdit(SampleHours.AddWorking(p.Raised, p.AnalysedAfter), new JsonObject { ["rootCause"] = p.RootCause, ["workaround"] = p.Workaround, ["knownError"] = true }));
        }

        if (p.Resolved is { } resolved)
        {
            var (at, code, notes) = resolved;
            steps.Add(new SampleEdit(at, SampleFields.End(code, notes)));
            steps.Add(new SampleEdit(at.AddDays(2), SampleFields.Status("closed")));
        }

        var level = Math.Min(p.Priority, 3);
        var fields = new JsonObject { ["category"] = p.Category, ["subcategory"] = p.Subcategory, ["impact"] = level, ["urgency"] = level };
        return new SampleTicket(p.Key, "problem", p.Title, p.Description, p.Requester, p.Priority, p.Group, Assignee: null, p.Raised, fields, steps) { Affects = [p.Affects] };
    }
}
