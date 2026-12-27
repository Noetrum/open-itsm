using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>Sample service requests made by phone, by email or with the general form rather than from the catalog, so they need no approval.</summary>
internal static class SampleRequests
{
    private const string Laptop = "laptop";

    /// <param name="Days">How many days ago; at a weekend, the Friday before.</param>
    /// <param name="Hours">Working hours until it was fulfilled.</param>
    /// <param name="Affects">A configuration item; <c>laptop</c> means the requester's own. Null when it's about none.</param>
    private sealed record Everyday(
        string Key, int Days, double Hour, double Hours, string Requester, int Priority, string Group, string Category, string? Subcategory, string Channel, string? Affects,
        string Title, string Description, string Resolution, string Code = "fulfilled");

    private static readonly Everyday[] Past =
    [
        new("license-cad", 26, 11, 19, "pedro", 3, "service-desk", "software", "license", "portal", Laptop, "Licence for the drawing software",
            "I need an editing licence for the drawing software, a viewer isn't enough.", "Licence assigned until the end of the year."),
        new("access-crm", 23, 9, 9, "aisha", 3, "applications", "access", "new_account", "email", "app-crm", "CRM account",
            "I've joined the sales team and need access to the CRM.", "Account created with the sales role."),
        new("printer-toner", 21, 14, 6, "lucas", 4, "service-desk", "hardware", "accessory", "walk_in", "svc-print", "Toner for the second-floor printer",
            "The printer says the black toner is almost empty.", "Replaced the toner and ordered two spares."),
        new("report-absence", 18, 13, 11, "priya", 3, "applications", "information", "report", "email", "app-hr", "List of absence bookings for the quarter",
            "I need a spreadsheet of all absences booked this quarter for my team.", "Report exported and sent; saved as a template for next time."),
        new("leaver-access", 15, 9, 8, "hannah", 2, "service-desk", "access", "remove_access", "email", "svc-identity", "Remove a leaver's access",
            "A contractor in my team finished on Friday. Please remove all access.", "Account disabled, licences freed and laptop returned."),
        new("files-restore", 12, 10, 5, "ingrid", 3, "server-team", "other", null, "portal", "srv-backup-01", "Restore a deleted folder",
            "I deleted the folder 'Contracts 2025' on the team share by mistake.", "Restored from last night's backup."),
        new("calendar-shared", 9, 9, 10, "sofia", 4, "service-desk", "access", "permission_change", "portal", "svc-email", "Shared calendar for the finance team",
            "One calendar we can all edit, for month-end deadlines.", "Calendar created; the finance group can edit it."),
        new("headset", 6, 11, 9, "daniel", 4, "service-desk", "hardware", "accessory", "portal", null, "Headset for calls", "Mine broke.", "Handed over at the Service Desk."),
        new("dock-home", 84, 10, 15, "olivia", 4, "service-desk", "hardware", "accessory", "email", null, "Docking station for working from home", "I work from home three days a week.", "Sent to the home address."),
        new("share-new", 81, 13, 6, "noah", 3, "server-team", "other", null, "portal", "srv-file-01", "New folder for the audit team",
            "A folder on the team share for the audit, for me, Fatima and Sofia only.", "Folder 'Audit 2026' created with access for the three of you."),
        new("report-tickets", 79, 9, 8, "manager", 3, "service-desk", "information", "report", "email", null, "Tickets per department last quarter", "For the quarterly review with the board.", "Report sent, with the totals per week added."),
        new("license-pdf", 74, 11, 5, "emma", 4, "service-desk", "software", "license", "chat", Laptop, "Licence for the PDF editor", "I need to edit contracts, not only read them.", "Licence assigned; it activates at the next sign-in."),
        new("group-suppliers", 72, 14, 4, "olivia", 3, "service-desk", "access", "permission_change", "email", "svc-files", "Access to the Suppliers folder for Diego",
            "Diego takes over supplier contracts from me on Monday.", "Diego can edit the folder from now on."),
        new("adapter-usb", 70, 10, 3, "kwame", 4, "service-desk", "hardware", "accessory", "walk_in", null, "USB-C to HDMI adapter", "For presentations at customers.", "Handed one over."),
        new("question-storage", 67, 9, 2, "samuel", 4, "service-desk", "information", "question", "portal", "svc-files", "Where should we keep large videos?",
            "Project videos are up to 20 GB each. The team share seems wrong for that.", "Explained the video archive and gave the Leeds team access."),
        new("files-restore-2", 64, 13, 4, "lucia", 3, "server-team", "other", null, "phone", "srv-backup-01", "Restore yesterday's version of a price list",
            "I saved over 'Prices 2026.xlsx' this morning.", "Yesterday's version is back, named 'Prices 2026 (restored).xlsx'."),
        new("access-hr-manager", 62, 9, 7, "tom", 3, "applications", "access", "permission_change", "email", "app-hr", "Approve leave for the Leeds team",
            "Zoe and Samuel report to me since this month, but I can't approve their leave.", "Added both to your team in the HR system."),
        new("monitor-second", 59, 11, 12, "fatima", 4, "service-desk", "hardware", "accessory", "portal", null, "Second monitor", "I compare spreadsheets all day.", "Installed at desk 2.16."),
        new("remove-group", 56, 10, 3, "henrik", 3, "service-desk", "access", "remove_access", "email", "app-crm", "Remove CRM access for an intern", "The internship ended last week.", "Account disabled; its customers moved to Henrik."),
        new("report-website", 54, 14, 9, "mei", 4, "applications", "information", "report", "email", "app-cms", "Most-read pages of the website", "For planning next quarter's campaign.", "List of the 50 most-read pages sent."),
        new("license-drawing-2", 50, 9, 16, "ingrid", 3, "service-desk", "software", "license", "portal", Laptop, "Drawing software for the bridge project", "Six months, for the bridge project.", "Licence assigned until the end of the project."),
        new("mailbox-rename", 48, 10, 4, "mei", 4, "applications", "other", null, "email", "app-mail", "Rename the marketing mailbox", "marketing@ should become campaigns@. Please keep the old address working.", "Renamed; mail to the old address still arrives."),
        new("keyboard-ergonomic", 45, 13, 18, "anika", 4, "service-desk", "hardware", "accessory", "email", null, "Ergonomic keyboard and mouse", "Advised by the company doctor.", "Ordered and handed over."),
        new("question-abroad", 41, 11, 1.5, "kwame", 4, "service-desk", "information", "question", "chat", "svc-vpn", "Can I use the VPN from Ghana?", "I'm visiting family for three weeks and will work the last one from there.", "Yes, for up to 30 days. Told security about the trip so sign-ins aren't blocked."),
        new("tablet-stand", 39, 9, 6, "zoe", 4, "service-desk", "hardware", "accessory", "portal", null, "Tablet for the Leeds reception", "For visitors to sign in.", "We no longer support tablets at reception; suggested the paper list for now.", "rejected"),
        new("distribution-list", 36, 14, 3, "diego", 4, "service-desk", "other", null, "email", "svc-email", "Mailing list for the operations team", "ops-all@ with everyone who reports to Olivia.", "List created; Olivia can change its members."),
        new("license-crm-extra", 33, 10, 14, "hannah", 3, "applications", "software", "license", "email", "app-crm", "Three more CRM licences", "Three people join sales next month.", "Two licences are ready; the third follows with the next order.", "partially_fulfilled"),
        new("files-restore-3", 30, 15, 6, "mila", 3, "server-team", "other", null, "portal", "srv-backup-01", "Restore a project folder from last month",
            "'Harbour phase 1' as it was at the end of last month, next to the current one.", "Restored beside the current folder."),
        new("access-finance-read", 28, 9, 5, "manager", 3, "applications", "access", "permission_change", "email", "app-finance", "Read access to the cost centre report", "To follow IT spending myself.", "Added the report to your start page."),
        new("projector-loan", 25, 13, 2, "emma", 4, "service-desk", "hardware", "accessory", "walk_in", null, "Borrow a projector for a week", "Training outside the office.", "Lent projector 2. Please return it on Friday."),
        new("question-signature", 22, 10, 1, "anika", 4, "service-desk", "information", "question", "chat", "svc-email", "How do I set the new email signature?", "The intranet page shows the old menu.", "Showed how, and updated the intranet page."),
        new("move-files-leeds", 20, 9, 13, "samuel", 3, "server-team", "other", null, "portal", "srv-file-02", "Move drawings to the Leeds file server", "The drawings of three projects are only used in Leeds.", "Moved over the weekend; the old folder has a link to the new place."),
        new("license-duplicate", 17, 11, 1, "pedro", 4, "service-desk", "software", "license", "email", Laptop, "Drawing software licence", "I still need the licence.", "Already assigned under the earlier request. Restart the program to pick it up.", "duplicate"),
        new("webcam", 14, 9, 7, "lucia", 4, "service-desk", "hardware", "accessory", "portal", null, "Webcam for a desktop", "The desktop at the sales counter has none.", "Installed and tested in a call."),
        new("report-devices", 10, 10, 6, "cab", 3, "service-desk", "information", "report", "email", null, "Laptops with less than a year of support", "To plan next year's replacements.", "List from the CMDB sent, with their users."),
        new("share-external", 8, 14, 5, "olivia", 3, "server-team", "other", null, "email", "srv-file-01", "Share a folder with our architect", "They need to read, not change, 'Office plans'.", "Shared through the customer portal instead, as files can't be opened from outside."),
        new("software-cancelled", 5, 13, 3, "noah", 4, "service-desk", "software", "install_software", "chat", Laptop, "Install the statistics package", "For the yearly forecast.", "Withdrawn: the reporting tool can do it.", "cancelled"),
        new("calendar-room", 4, 9, 6, "zoe", 4, "service-desk", "access", "permission_change", "portal", "svc-email", "Book the Leeds meeting room from the calendar", "We still use a paper list.", "The room is in the calendar; Zoe approves bookings over a day."),
        new("access-payroll-test", 2, 9, 12, "sofia", 3, "applications", "access", "new_account", "email", "app-payroll-test", "Try the new payroll release", "I'd like to check the year-end screens before the upgrade.", "Account on the test system created."),
        new("cable-office", 1, 11, 9, "ben", 4, "service-desk", "hardware", "accessory", "portal", null, "Longer network cable at reception", "The desk moved a metre.", "Fitted a five-metre cable."),
    ];

    public static IEnumerable<SampleTicket> All(SampleDataSet data) => [.. Past.Select((p, turn) => ToTicket(data, p, turn)), .. Current(data)];

    private static SampleTicket ToTicket(SampleDataSet data, Everyday p, int turn)
    {
        var raised = SampleHours.Workday(data, -p.Days, p.Hour + (turn * 13 % 50 / 60d));
        var done = SampleHours.AddWorking(raised, p.Hours);
        var level = Math.Min(p.Priority, 3);
        return new SampleTicket(p.Key, "service_request", p.Title, p.Description, p.Requester, p.Priority, p.Group, Assignee: null, raised,
            SampleFields.Itil(p.Category, p.Subcategory, p.Channel, level, level),
            [
                new SampleEdit(SampleHours.AddWorking(raised, Math.Min(p.Hours / 3, 4)), SampleFields.Start(data, SampleFields.Member(p.Group, turn, p.Requester))),
                new SampleEdit(done, SampleFields.End(p.Code, p.Resolution)),
                new SampleEdit(SampleHours.AddWorking(done, 30), SampleFields.Status("closed")),
            ])
        {
            Affects = p.Affects is null ? [] : [p.Affects == Laptop ? $"{Laptop}:{p.Requester}" : p.Affects],
        };
    }

    /// <summary>Open when the data is loaded, whatever day that is.</summary>
    private static SampleTicket[] Current(SampleDataSet data)
    {
        var now = data.Now;
        SampleEdit Start(double hoursAgo, string assignee) => new(now.AddHours(-hoursAgo), SampleFields.Start(data, assignee));
        return
        [
            new("new-laptop", "service_request", "Laptop for a new starter", "Lucas joins the finance team on the 1st and needs a laptop.", "priya", 3, "service-desk", null, now.AddHours(-72),
                SampleFields.Itil("hardware", "new_device", "phone", impact: 3, urgency: 2)
                    .With("requestedForId", data.Get(SampleDataSet.Kinds.Person, "lucas").ToString())
                    .With("dueAt", SampleHours.Iso(now.AddDays(10)))
                    .With("businessJustification", "New finance analyst starting on the 1st; needs a standard laptop with the finance software."),
                [Start(70, "agent")]) { Affects = ["lt-0201"] },
            new("vpn-access", "service_request", "VPN access for a contractor", "Please give our auditor VPN access for the next two weeks.", "tom", 3, "service-desk", null, now.AddHours(-20),
                SampleFields.Itil("access", "new_account", "email", impact: 3, urgency: 3)
                    .With("dueAt", SampleHours.Iso(now.AddDays(3)))
                    .With("businessJustification", "External audit fieldwork; access ends when the audit closes."), []) { Affects = ["svc-vpn"] },
            new("install-vscode", "service_request", "Install Visual Studio Code", "I need VS Code for editing scripts.", "user", 4, "service-desk", null, now.AddHours(-120),
                SampleFields.Itil("software", "install_software", "email", impact: 3, urgency: 3).With("businessJustification", "Maintaining the team's reporting scripts."),
                [Start(118, "agent"), new SampleEdit(now.AddHours(-117), SampleFields.End("fulfilled", "Installed from the software centre.")), new SampleEdit(now.AddHours(-72), SampleFields.Status("closed"))])
                { Affects = ["laptop:user"] },
            new("finance-mailbox", "service_request", "Access to the finance shared mailbox", "I've moved to the finance team and need the finance@ shared mailbox.", "sofia", 3, "service-desk", null, now.AddHours(-28),
                SampleFields.Itil("access", "permission_change", "email", impact: 3, urgency: 2).With("businessJustification", "Moved to finance; the mailbox is part of the role."),
                [Start(26, "agent")]) { Affects = ["svc-email"] },
            new("report-tool", "service_request", "Reporting tool for the finance team", "Five people need the reporting tool before the year-end closing.", "sofia", 3, "service-desk", null, now.AddHours(-50),
                SampleFields.Itil("software", "install_software", "email", impact: 3, urgency: 2)
                    .With("dueAt", SampleHours.Iso(now.AddDays(5)))
                    .With("businessJustification", "Year-end closing; the spreadsheets take two days each month."),
                [Start(46, "nina"), new SampleNote(now.AddHours(-45), "Internal", "Three licences are free. Ordered two more; delivery takes two days."), new SampleEdit(now.AddHours(-44.9), SampleFields.Status("on_hold"))]) { Affects = ["app-finance"] },
            new("report-licences", "service_request", "Overview of unused licences", "Which paid licences weren't used in the last three months?", "manager", 3, "service-desk", null, now.AddHours(-25),
                SampleFields.Itil("information", "report", "email", impact: 3, urgency: 3).With("dueAt", SampleHours.Iso(now.AddDays(7))), [Start(22, "grace")]),
            new("question-archive", "service_request", "How long do we keep email?", "A customer asks for a message from five years ago.", "aisha", 4, "service-desk", null, now.AddHours(-5),
                SampleFields.Itil("information", "question", "chat", impact: 3, urgency: 3), []) { Affects = ["svc-email"] },
            new("spare-charger", "service_request", "Spare laptop charger", "One for the office, so I don't carry mine around.", "diego", 4, "service-desk", null, now.AddHours(-3),
                SampleFields.Itil("hardware", "accessory", "walk_in", impact: 3, urgency: 3), []),
        ];
    }
}
