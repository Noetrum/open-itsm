using System.Text.Json.Nodes;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>The past month's everyday tickets, so lists, dashboards and SLA figures have something to show.</summary>
internal static class SampleTicketHistory
{
    private const string Incident = "incident";
    private const string Request = "service_request";

    /// <summary>A finished ticket.</summary>
    /// <param name="Days">How many days ago it was raised.</param>
    /// <param name="Hour">The hour (UTC) it was raised.</param>
    /// <param name="Hours">How long it took.</param>
    private sealed record Past(
        string Key, string TypeKey, int Days, int Hour, double Hours, string Requester, int Priority, string Group, string Assignee,
        string Category, string Subcategory, string Channel, string Title, string Description, string Code, string Resolution, bool Closed = true);

    private static readonly Past[] Finished =
    [
        new("wifi-guests", Incident, 29, 9, 3, "hannah", 3, "network", "omar", "network", "wifi", "phone", "Guest Wi-Fi asks for a password",
            "Visitors in the meeting rooms are asked for a password they don't have.", "solved_permanently", "The guest network had been switched to the staff profile. Switched it back."),
        new("payslip-missing", Incident, 28, 10, 7, "james", 3, "applications", "nina", "software", "application_error", "portal", "My payslip is missing from the portal",
            "Last month's payslip isn't listed, the earlier ones are.", "solved_permanently", "The publishing job had skipped two employees. Published both payslips."),
        new("monitor-dead", Incident, 27, 13, 26, "ben", 4, "service-desk", "omar", "hardware", "peripheral", "walk_in", "Second monitor stays black",
            "The left monitor at desk 2.14 no longer turns on.", "solved_permanently", "Replaced the monitor from stock."),
        new("vpn-new-phone", Incident, 26, 8, 2, "ingrid", 3, "service-desk", "nina", "access", "password", "phone", "Can't approve sign-ins after getting a new phone",
            "I changed phones and can no longer approve the VPN sign-in.", "user_guidance", "Reset the sign-in method and set up the new phone together."),
        new("license-cad", Request, 26, 11, 49, "pedro", 3, "service-desk", "omar", "software", "license", "portal", "Licence for the drawing software",
            "I need an editing licence for the drawing software, a viewer isn't enough.", "fulfilled", "Licence assigned until the end of the year."),
        new("mail-delay", Incident, 24, 7, 5, "manager", 2, "applications", "agent", "email", "mail_delivery", "email", "Emails to customers arrive hours late",
            "Several customers got yesterday's quotes only this morning.", "solved_permanently", "The outgoing queue was stuck on one oversized message. Removed it and lowered the size limit."),
        new("access-crm", Request, 23, 9, 20, "aisha", 3, "applications", "nina", "access", "new_account", "portal", "CRM account",
            "I've joined the sales team and need access to the CRM.", "fulfilled", "Account created with the sales role."),
        new("backup-failed", Incident, 22, 6, 9, "lead", 2, "server-team", "nina", "software", "application_error", "monitoring", "Nightly backup failed two nights running",
            "Monitoring: job files-nightly on srv-backup-01 failed on two consecutive nights.", "solved_permanently", "The backup volume was full. Removed expired sets and ran the job again."),
        new("printer-toner", Request, 21, 14, 6, "lucas", 4, "service-desk", "omar", "hardware", "accessory", "walk_in", "Toner for the second-floor printer",
            "The printer says the black toner is almost empty.", "fulfilled", "Replaced the toner and ordered two spares."),
        new("crm-login", Incident, 20, 9, 4, "hannah", 2, "applications", "agent", "software", "application_error", "phone", "Nobody in sales can sign in to the CRM",
            "The CRM shows 'session expired' right after signing in, for the whole team.", "solved_workaround", "Told the team to use a private window until the vendor's fix. See the linked problem."),
        new("laptop-battery", Incident, 19, 10, 52, "daniel", 4, "service-desk", "nina", "hardware", "laptop", "portal", "Laptop battery lasts half an hour",
            "It used to last a whole day.", "solved_permanently", "Battery replaced under warranty."),
        new("report-absence", Request, 18, 13, 27, "priya", 3, "applications", "agent", "information", "report", "email", "List of absence bookings for the quarter",
            "I need a spreadsheet of all absences booked this quarter for my team.", "fulfilled", "Report exported and sent; saved as a template for next time."),
        new("files-full", Incident, 17, 8, 3, "tom", 2, "server-team", "agent", "software", "performance", "portal", "Can't save files on the team share",
            "Saving anything on the T: drive fails with 'not enough space'.", "solved_permanently", "Extended the volume by 500 GB and added a warning at 80%."),
        new("meeting-audio", Incident, 16, 12, 1, "sofia", 3, "service-desk", "omar", "email", "meetings", "chat", "No sound in the big meeting room",
            "Remote colleagues can't hear us from the Aurora room.", "solved_permanently", "The room microphone was unplugged. Labelled the cable."),
        new("leaver-access", Request, 15, 9, 8, "hannah", 2, "service-desk", "agent", "access", "remove_access", "email", "Remove a leaver's access",
            "A contractor in my team finished on Friday. Please remove all access.", "fulfilled", "Account disabled, licences freed and laptop returned."),
        new("website-slow", Incident, 14, 11, 6, "mei", 2, "applications", "nina", "software", "performance", "monitoring", "Public website is slow",
            "Monitoring: average response time above 4 seconds for 15 minutes.", "solved_permanently", "One of the two web servers had dropped out of the load balancer. Put it back."),
        new("password-reset", Incident, 13, 8, 0.5, "pedro", 3, "service-desk", "omar", "access", "password", "phone", "Forgot my password after the holidays",
            "I can't remember my password and the reset email goes to my work address.", "user_guidance", "Verified by manager and reset the password."),
        new("files-restore", Request, 12, 10, 5, "ingrid", 3, "server-team", "nina", "other", "", "portal", "Restore a deleted folder",
            "I deleted the folder 'Contracts 2025' on the team share by mistake.", "fulfilled", "Restored from last night's backup."),
        new("wifi-floor-2", Incident, 11, 9, 7, "ben", 3, "network", "omar", "network", "wifi", "portal", "Wi-Fi keeps dropping on the second floor",
            "Around the kitchen the Wi-Fi drops every few minutes.", "solved_permanently", "Moved access point ap-office-02 to a free channel."),
        new("crm-export", Incident, 10, 14, 31, "aisha", 3, "applications", "agent", "software", "application_error", "portal", "CRM export is empty",
            "Exporting my customer list gives a file with only the headings.", "user_guidance", "The export follows the active filter. Showed how to clear it."),
        new("calendar-shared", Request, 9, 9, 24, "sofia", 4, "service-desk", "nina", "access", "permission_change", "portal", "Shared calendar for the finance team",
            "One calendar we can all edit, for month-end deadlines.", "fulfilled", "Calendar created; the finance group can edit it."),
        new("laptop-slow", Incident, 8, 13, 45, "james", 4, "service-desk", "omar", "hardware", "laptop", "portal", "Laptop takes ten minutes to start",
            "It has been getting slower for weeks.", "solved_permanently", "Disk was nearly full. Cleaned it up and removed old profiles.", Closed: false),
        new("website-cert", Incident, 7, 7, 2, "mei", 1, "applications", "agent", "software", "application_error", "monitoring", "Website certificate has expired",
            "Browsers warn that www.noetrum.test isn't safe.", "solved_permanently", "Renewed the certificate and turned on automatic renewal.", Closed: false),
        new("headset", Request, 6, 11, 22, "daniel", 4, "service-desk", "nina", "hardware", "accessory", "portal", "Headset for calls",
            "Mine broke.", "fulfilled", "Handed over at the Service Desk.", Closed: false),
        new("locked-friday", Incident, 5, 8, 1, "lucas", 3, "service-desk", "omar", "access", "locked_account", "phone", "Account locked again",
            "Second time this week.", "user_guidance", "An old mapped drive still used the previous password. Removed it.", Closed: false),
        new("mailbox-full", Incident, 4, 10, 5, "tom", 3, "service-desk", "nina", "email", "mailbox", "email", "Mailbox full",
            "I can't send mail because my mailbox is full.", "solved_permanently", "Turned on the online archive.", Closed: false),
    ];

    public static IEnumerable<ServiceDeskSampleData.SampleItem> Items => [.. Finished.Select(ToItem), .. Others];

    private static ServiceDeskSampleData.SampleItem ToItem(Past p) => new(
        p.Key, p.TypeKey, p.Title, p.Description, p.Requester, p.Priority, p.Group, p.Assignee,
        _ =>
        {
            var fields = ServiceDeskSampleData.Itil(p.Category, p.Subcategory.Length == 0 ? null : p.Subcategory, p.Channel, impact: Math.Min(p.Priority, 3), urgency: Math.Min(p.Priority, 3));
            if (p.TypeKey == Incident)
            {
                fields["severity"] = p.Priority;
            }

            var resolved = ServiceDeskSampleData.Status("resolved").With("resolutionCode", p.Code).With("resolutionNotes", p.Resolution);
            JsonObject[] steps = [fields, ServiceDeskSampleData.Status("in_progress"), resolved];
            return p.Closed ? [.. steps, ServiceDeskSampleData.Status("closed")] : steps;
        })
    {
        Raised = data => ServiceDeskSampleData.At(data, -p.Days, p.Hour),
        PickedUpAfter = TimeSpan.FromHours(Math.Min(p.Hours / 4, 3)),
        FinishedAfter = TimeSpan.FromHours(p.Hours),
    };

    /// <summary>Work still going on, and finished problems and changes.</summary>
    private static ServiceDeskSampleData.SampleItem[] Others =>
    [
        new("crm-problem", "problem", "CRM sessions expire right after sign-in",
            "The whole sales team lost their sessions at once, twice this month.", "agent", 2, "applications", "agent",
            _ => [new JsonObject
                {
                    ["category"] = "software", ["subcategory"] = "application_error", ["impact"] = 2, ["urgency"] = 2,
                    ["rootCause"] = "The vendor's release 2026.3 rejects session cookies written by the previous release.",
                    ["workaround"] = "Sign in from a private window, or clear the cookies for crm.noetrum.test.",
                    ["knownError"] = true,
                },
                ServiceDeskSampleData.Status("in_progress"),
                ServiceDeskSampleData.Status("resolved").With("resolutionCode", "root_cause_fixed").With("resolutionNotes", "Fixed by the vendor in 2026.3.1.")])
        {
            Raised = data => ServiceDeskSampleData.At(data, -20, 14),
            PickedUpAfter = TimeSpan.FromHours(2),
            FinishedAfter = TimeSpan.FromHours(150),
        },
        new("web-server-added", "change", "Add a second web server for the website",
            "Bring srv-web-02 into service behind lb-web-01.", "nina", 3, "server-team", "nina",
            d => [ServiceDeskSampleData.Change("infrastructure", "standard", risk: 3, impact: 2, ServiceDeskSampleData.At(d, -16, 20), hours: 2,
                    "Install srv-web-02 from the standard image, deploy the site, add it to the pool.", "Remove srv-web-02 from the pool.", "Open the site through each server; check the load balancer's health page."),
                ServiceDeskSampleData.Status("in_progress"),
                ServiceDeskSampleData.Status("resolved").With("resolutionCode", "successful").With("resolutionNotes", "Both servers take traffic."),
                ServiceDeskSampleData.Status("closed")])
        {
            Raised = data => ServiceDeskSampleData.At(data, -18, 9),
            PickedUpAfter = TimeSpan.FromHours(59),
            FinishedAfter = TimeSpan.FromHours(61),
        },
        new("payroll-upgrade", "change", "Upgrade payroll to 12.5",
            "Quarterly vendor release with the new tax tables.", "agent", 3, "applications", "agent",
            d => [ServiceDeskSampleData.Change("application", "normal", risk: 2, impact: 2, ServiceDeskSampleData.At(d, 13, 18), hours: 4,
                "Back up payroll-db, install 12.5 on srv-app-01, run the database update, start the service.",
                "Restore payroll-db from the backup and put 12.4 back.",
                "Calculate last month's payroll again on the test system and compare; then a smoke test in production.")])
        {
            Raised = data => ServiceDeskSampleData.At(data, -3, 10),
        },
        new("wifi-slow-calls", "incident", "Video calls stutter at reception",
            "Calls from the front desk freeze every few minutes since Monday.", "ben", 3, "service-desk", null,
            _ => [ServiceDeskSampleData.Itil("network", "wifi", "portal", impact: 3, urgency: 2).With("severity", 3)])
        {
            Raised = data => data.Now.AddHours(-3),
        },
        new("vendor-docking", "incident", "Docking station doesn't charge the laptop",
            "The screen works but the battery keeps draining.", "ingrid", 4, "service-desk", "omar",
            _ => [ServiceDeskSampleData.Itil("hardware", "peripheral", "portal", impact: 3, urgency: 3).With("severity", 4), ServiceDeskSampleData.Status("in_progress"), ServiceDeskSampleData.Status("on_hold")],
            [("Public", "We've ordered a replacement power supply. It should arrive next week."), ("Internal", "Vendor case 00482913.")])
        {
            Raised = data => ServiceDeskSampleData.At(data, -6, 9),
            PickedUpAfter = TimeSpan.FromHours(3),
            FinishedAfter = TimeSpan.FromHours(20),
        },
        new("invoice-pdf", "incident", "Invoices come out without the logo",
            "Since this morning invoices from the CRM have an empty box where our logo should be.", "hannah", 3, "applications", "nina",
            _ => [ServiceDeskSampleData.Itil("software", "application_error", "email", impact: 2, urgency: 3).With("severity", 3), ServiceDeskSampleData.Status("in_progress")])
        {
            Raised = data => data.Now.AddHours(-7),
        },
        new("report-tool", "service_request", "Reporting tool for the finance team",
            "Five people need the reporting tool before the year-end closing.", "sofia", 3, "service-desk", "nina",
            d => [ServiceDeskSampleData.Itil("software", "install_software", "portal", impact: 3, urgency: 2)
                    .With("dueAt", ServiceDeskSampleData.Iso(d.Now.AddDays(5)))
                    .With("businessJustification", "Year-end closing; the spreadsheets take two days each month."),
                ServiceDeskSampleData.Status("in_progress")])
        {
            Raised = data => ServiceDeskSampleData.At(data, -2, 9),
        },
    ];
}
