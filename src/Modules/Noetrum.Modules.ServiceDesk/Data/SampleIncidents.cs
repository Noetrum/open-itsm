using System.Text.Json.Nodes;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>Sample incidents: three months of everyday ones, a few major ones, and those being worked on now.</summary>
internal static class SampleIncidents
{
    private const string Laptop = "laptop";
    private const string Phone = "phone";

    /// <summary>One time something went wrong.</summary>
    /// <param name="Days">How many days ago; at a weekend, the Friday before unless monitoring raised it.</param>
    /// <param name="Hour">The hour (UTC).</param>
    /// <param name="Detail">Replaces <c>{0}</c> in the texts.</param>
    private sealed record Time(int Days, double Hour, string Requester, string Detail = "");

    /// <summary>Something that goes wrong, once or every so often. The second time's key ends in <c>-2</c>, and so on.</summary>
    /// <param name="Affects">A configuration item; <c>laptop</c> and <c>phone</c> mean the requester's own.</param>
    /// <param name="Hours">Working hours until it's resolved, or for priority 1, hours around the clock.</param>
    private sealed record Everyday(
        string Key, int Priority, string Group, string Category, string Subcategory, string Channel, string Affects,
        string Title, string Description, string Code, string Resolution, double Hours, Time[] Times);

    private static readonly Everyday[] Past =
    [
        // Network
        new("wifi-guests", 3, "network", "network", "wifi", "phone", "svc-wifi", "Guest Wi-Fi asks for a password",
            "Visitors in the meeting rooms are asked for a password they don't have.", "solved_permanently", "The guest network had been switched to the staff profile. Switched it back.", 3, [new(29, 9, "hannah")]),
        new("wifi-floor-2", 3, "network", "network", "wifi", "portal", "ap-office-02", "Wi-Fi keeps dropping on the second floor",
            "Around the kitchen the Wi-Fi drops every few minutes.", "solved_workaround", "Moved access point ap-office-02 to a free channel. See the linked problem for the lasting fix.", 7, [new(11, 9, "ben")]),
        new("vpn-slow", 3, "network", "network", "vpn", "email", "vpn-gw-01", "VPN is very slow",
            "Opening files over the VPN takes minutes {0}.", "solved_workaround", "The gateway was busy. Moved the largest file transfers to the evening.", 6,
            [new(66, 10, "olivia", "in the mornings"), new(37, 9, "kwame", "since yesterday"), new(12, 10, "emma", "around ten o'clock")]),
        new("vpn-client-old", 3, "network", "network", "vpn", "portal", Laptop, "VPN client says it is out of date",
            "The VPN client refuses to connect and asks for an update I can't install.", "solved_permanently", "Installed the current client from the software centre.", 3,
            [new(52, 8, "diego"), new(34, 11, "zoe")]),
        new("network-socket", 4, "network", "network", "connectivity", "portal", "sw-office-02", "No network at desk {0}",
            "The network socket at desk {0} doesn't work; the one next to it does.", "solved_permanently", "The switch port was disabled after the last move. Enabled it and tested the socket.", 9,
            [new(80, 9, "lucia", "3.07"), new(47, 13, "samuel", "2.21"), new(19, 9, "anika", "3.15")]),
        new("leeds-offline", 1, "network", "network", "connectivity", "phone", "rt-wan-02", "The Leeds office has no network",
            "Nobody in Leeds can reach the internet or our systems since a few minutes ago.", "solved_permanently", "The provider had cut the line during works. Traffic went over the mobile backup until they repaired it.", 3.5, [new(73, 9, "zoe")]),
        new("switch-port-errors", 3, "network", "network", "connectivity", "monitoring", "sw-office-03", "Errors on an uplink of sw-office-03",
            "Monitoring: more than 1% of packets on port 48 have errors.", "solved_permanently", "Replaced the fibre patch cable.", 8, [new(44, 6, "marek")]),
        new("dns-slow", 2, "network", "network", "connectivity", "monitoring", "srv-dc-01", "Internal names resolve slowly",
            "Monitoring: name lookups on srv-dc-01 take more than two seconds.", "solved_permanently", "An external DNS server it forwarded to was gone. Removed it from the list.", 4, [new(59, 7, "yuki")]),
        new("wifi-leeds", 3, "network", "network", "wifi", "phone", "ap-leeds-01", "Weak Wi-Fi in the Leeds meeting room",
            "Calls drop when the door of the meeting room is closed.", "solved_workaround", "Raised the transmit power. Newer access points for Leeds are planned.", 12, [new(31, 14, "samuel")]),

        // Applications
        new("payslip-missing", 3, "applications", "software", "application_error", "portal", "app-payroll", "My payslip is missing from the portal",
            "Last month's payslip isn't listed, the earlier ones are.", "solved_permanently", "The publishing job had skipped two employees. Published both payslips.", 7, [new(28, 10, "james"), new(58, 11, "fatima")]),
        new("payroll-cert", 2, "applications", "software", "application_error", "phone", "cert-payroll", "Browsers warn that payroll isn't safe",
            "Everyone in finance sees a certificate warning when opening payroll.", "solved_permanently", "The certificate had expired overnight. Installed the renewed one.", 2, [new(62, 8, "sofia")]),
        new("crm-login", 2, "applications", "software", "application_error", "phone", "app-crm", "Nobody in sales can sign in to the CRM",
            "The CRM shows 'session expired' right after signing in, for the whole team.", "solved_workaround", "Told the team to use a private window until the vendor's fix. See the linked problem.", 4, [new(20, 9, "hannah")]),
        new("crm-export", 3, "applications", "software", "application_error", "portal", "app-crm", "CRM export is empty",
            "Exporting my customer list gives a file with only the headings.", "user_guidance", "The export follows the active filter. Showed how to clear it.", 11, [new(10, 14, "aisha"), new(65, 9, "lucia")]),
        new("crm-duplicate", 4, "applications", "software", "application_error", "portal", "app-crm", "Customer appears twice in the CRM",
            "{0} is in the CRM twice, with different orders under each.", "solved_permanently", "Merged the two records and kept all orders.", 10,
            [new(78, 13, "kwame", "Bridge & Co"), new(43, 10, "henrik", "Lakeside Foods"), new(16, 15, "aisha", "Alder Logistics")]),
        new("website-slow", 2, "applications", "software", "performance", "monitoring", "lb-web-01", "Public website is slow",
            "Monitoring: average response time above 4 seconds for 15 minutes.", "solved_permanently", "One of the two web servers had dropped out of the load balancer. Put it back.", 6, [new(14, 11, "elena")]),
        new("website-cert", 1, "applications", "software", "application_error", "monitoring", "cert-website", "Website certificate has expired",
            "Browsers warn that www.noetrum.test isn't safe.", "solved_permanently", "Renewed the certificate and turned on automatic renewal.", 2, [new(7, 7, "mei")]),
        new("website-form", 3, "applications", "software", "application_error", "email", "app-cms", "Contact form on the website doesn't send",
            "Customers tell us the contact form shows an error after they press Send.", "solved_permanently", "The form still used a mailbox that was renamed. Pointed it at the new one.", 5, [new(39, 10, "mei")]),
        new("finance-report-wrong", 2, "applications", "software", "application_error", "phone", "app-finance", "Finance reporting shows last month's figures",
            "The daily figures haven't changed since {0}.", "solved_permanently", "The nightly import had stopped on a malformed row. Corrected the row and ran the import again.", 5,
            [new(71, 8, "sofia", "Monday"), new(26, 8, "fatima", "the weekend")]),
        new("hr-leave", 3, "applications", "software", "application_error", "portal", "app-hr", "Can't book leave in the HR system",
            "Booking {0} gives 'no entitlement found', but I have days left.", "solved_permanently", "The entitlement for this year was missing. Added it.", 8,
            [new(69, 12, "emma", "two weeks in the summer"), new(49, 9, "noah", "a Friday"), new(18, 10, "pedro", "the last week of the year")]),
        new("intranet-search", 4, "applications", "software", "performance", "portal", "app-intranet", "Intranet search finds nothing",
            "Searching for any word on the intranet returns no results.", "solved_permanently", "The search index was damaged. Rebuilt it overnight.", 14, [new(35, 13, "olivia")]),
        new("portal-down", 1, "applications", "software", "application_error", "monitoring", "svc-portal", "Customer portal is down",
            "Monitoring: the customer portal answers with an error on every page.", "solved_workaround", "The database had run out of connections. Failed over to the second server; the cause is in the linked problem.", 2.5, [new(38, 13, "elena")]),
        new("portal-upload", 3, "applications", "software", "application_error", "email", "app-portal", "Customers can't upload large files",
            "Files over 20 MB fail in the customer portal. It worked last week.", "solved_permanently", "The last release had reset the size limit. Set it back to 100 MB.", 9, [new(24, 11, "henrik")]),
        new("sso-down", 1, "applications", "access", "password", "phone", "svc-identity", "Nobody can sign in to anything",
            "Signing in to email, the CRM and payroll fails for everyone with a blank page.", "solved_workaround", "The sign-in service was out of memory on both servers. Restarted them; the cause is in the linked problem.", 1.5, [new(64, 8, "hannah")]),

        // Servers
        new("backup-failed", 2, "server-team", "software", "application_error", "monitoring", "srv-backup-01", "Nightly backup failed two nights running",
            "Monitoring: job files-nightly on srv-backup-01 failed on two consecutive nights.", "solved_permanently", "The backup volume was full. Removed expired sets and ran the job again.", 9, [new(22, 6, "raj")]),
        new("files-full", 2, "server-team", "software", "performance", "portal", "srv-file-01", "Can't save files on the team share",
            "Saving anything on the T: drive fails with 'not enough space'.", "solved_permanently", "Extended the volume by 500 GB and added a warning at 80%.", 4, [new(17, 8, "tom")]),
        new("files-locked", 3, "server-team", "software", "application_error", "phone", "srv-file-01", "Spreadsheet locked by someone who has left",
            "{0} opens read-only: 'locked for editing' by a colleague who no longer works here.", "solved_permanently", "Closed the open file on the server.", 1,
            [new(75, 9, "noah", "The budget file"), new(40, 14, "olivia", "The price list"), new(9, 10, "lucas", "The month-end checklist")]),
        new("server-cpu", 3, "server-team", "software", "performance", "monitoring", "srv-app-02", "High CPU on srv-app-02",
            "Monitoring: CPU above 95% for 30 minutes.", "solved_permanently", "A report was running in a loop. Stopped it and corrected its schedule.", 3, [new(55, 7, "viktor"), new(21, 12, "raj")]),
        new("server-disk", 3, "server-team", "software", "performance", "monitoring", "srv-mon-01", "Disk almost full on srv-mon-01",
            "Monitoring: less than 10% free on the data volume.", "solved_permanently", "Shortened how long detailed metrics are kept from 90 to 30 days.", 6, [new(50, 6, "viktor")]),
        new("backup-tape", 3, "server-team", "software", "application_error", "monitoring", "app-backup", "Backup of the HR database took nine hours",
            "Monitoring: job hr-nightly ran into office hours.", "not_reproducible", "The next three runs took 40 minutes, as usual. Keeping an eye on it.", 24, [new(33, 7, "raj")]),
        new("host-fan", 2, "server-team", "hardware", "peripheral", "monitoring", "hv-02", "Fan failure in hv-02",
            "Monitoring: fan 3 of hv-02 stopped. The host stays within its temperature limits.", "solved_permanently", "The supplier replaced the fan under warranty while the host was running.", 9, [new(46, 5, "viktor")]),

        // Email and collaboration
        new("mail-delay", 2, "applications", "email", "mail_delivery", "email", "app-mail", "Emails to customers arrive hours late",
            "Several customers got yesterday's quotes only this morning.", "solved_permanently", "The outgoing queue was stuck on one oversized message. Removed it and lowered the size limit.", 5, [new(24, 7, "manager")]),
        new("mail-spam", 3, "applications", "email", "mail_delivery", "portal", "app-mail", "Customer's email ends up in junk",
            "Mail from {0} always lands in my junk folder.", "solved_permanently", "Their domain had a faulty sender record. Allowed it for us and told their IT.", 6,
            [new(76, 11, "aisha", "one of our largest customers"), new(41, 9, "henrik", "our transport partner")]),
        new("mailbox-full", 3, "service-desk", "email", "mailbox", "email", "svc-email", "Mailbox full",
            "I can't send mail because my mailbox is full.", "solved_permanently", "Turned on the online archive.", 5, [new(4, 10, "tom"), new(53, 15, "pedro"), new(82, 9, "ingrid")]),
        new("meeting-audio", 3, "service-desk", "email", "meetings", "chat", "dt-0202", "No sound in the {0} room",
            "Remote colleagues can't hear us from the {0} room.", "solved_permanently", "The room microphone was unplugged. Labelled the cable.", 1,
            [new(16, 12, "sofia", "Aurora"), new(57, 10, "emma", "Borealis")]),
        new("calendar-invites", 4, "service-desk", "email", "meetings", "portal", "svc-email", "Meeting invitations arrive an hour off",
            "Invitations from customers abroad show one hour late in my calendar.", "user_guidance", "The calendar was set to another time zone after a trip. Showed where to change it.", 5, [new(30, 9, "kwame"), new(70, 13, "diego")]),
        new("phishing", 2, "service-desk", "email", "mail_delivery", "email", "svc-email", "Suspicious email: '{0}'",
            "I got an email that looks fake, titled '{0}'. I didn't click anything.", "user_guidance", "It was phishing. Blocked the sender, removed the message from all mailboxes and thanked the reporter.", 2,
            [new(68, 9, "fatima", "Your parcel is waiting"), new(36, 8, "james", "Invoice overdue"), new(13, 11, "anika", "Payroll details to confirm")]),

        // Access
        new("vpn-new-phone", 3, "service-desk", "access", "password", "phone", "svc-identity", "Can't approve sign-ins after getting a new phone",
            "I changed phones and can no longer approve the VPN sign-in.", "user_guidance", "Reset the sign-in method and set up the new phone together.", 2, [new(26, 8, "ingrid"), new(51, 9, "henrik"), new(8, 9, "olivia")]),
        new("password-reset", 3, "service-desk", "access", "password", "phone", "svc-identity", "Forgot my password after the holidays",
            "I can't remember my password and the reset email goes to my work address.", "user_guidance", "Verified by manager and reset the password.", 0.5,
            [new(13, 8, "pedro"), new(77, 8, "lucia"), new(42, 8, "samuel")]),
        new("locked-friday", 3, "service-desk", "access", "locked_account", "phone", "svc-identity", "Account locked again",
            "Second time this week.", "user_guidance", "An old mapped drive still used the previous password. Removed it.", 1, [new(5, 8, "lucas"), new(61, 14, "ben"), new(32, 9, "mila")]),
        new("permission-share", 3, "service-desk", "access", "permissions", "portal", "svc-files", "Lost access to the {0} folder",
            "Since this morning the {0} folder on the team share says 'access denied'.", "solved_permanently", "The group had been removed by mistake in the last clean-up. Put it back.", 4,
            [new(72, 9, "noah", "Budget"), new(45, 10, "emma", "Suppliers"), new(15, 9, "mila", "Projects")]),
        new("crm-permissions", 3, "applications", "access", "permissions", "portal", "app-crm", "Can't see my team's quotes in the CRM",
            "I moved to another sales team and only see my own quotes.", "solved_permanently", "Moved the account to the new team in the CRM.", 5, [new(27, 10, "lucia")]),

        // Laptops, phones and desks
        new("monitor-dead", 4, "service-desk", "hardware", "peripheral", "walk_in", Laptop, "Second monitor stays black",
            "The left monitor at desk {0} no longer turns on.", "solved_permanently", "Replaced the monitor from stock.", 11, [new(27, 13, "ben", "2.14"), new(63, 11, "anika", "3.15")]),
        new("laptop-battery", 4, "service-desk", "hardware", "laptop", "portal", Laptop, "Laptop battery lasts half an hour",
            "It used to last a whole day.", "solved_permanently", "Battery replaced under warranty.", 22, [new(19, 10, "daniel"), new(74, 10, "olivia")]),
        new("laptop-slow", 4, "service-desk", "hardware", "laptop", "portal", Laptop, "Laptop takes ten minutes to start",
            "It has been getting slower for weeks.", "solved_permanently", "Disk was nearly full. Cleaned it up and removed old profiles.", 15, [new(8, 13, "james"), new(56, 14, "lucas")]),
        new("laptop-keyboard", 4, "service-desk", "hardware", "laptop", "walk_in", Laptop, "Some keys on my laptop don't work",
            "The {0} only work when I press them hard.", "solved_permanently", "Replaced the keyboard under warranty; lent a spare laptop meanwhile.", 20,
            [new(67, 9, "kwame", "E and R keys"), new(23, 11, "priya", "arrow keys")]),
        new("laptop-coffee", 2, "service-desk", "hardware", "laptop", "walk_in", Laptop, "Coffee over my laptop",
            "It turned itself off and doesn't start. I present to a customer this afternoon.", "solved_permanently", "Handed out a prepared spare laptop within the hour. The broken one went to the supplier.", 1, [new(48, 10, "henrik")]),
        new("laptop-update", 3, "service-desk", "software", "installation", "portal", Laptop, "Windows update fails every day",
            "Every morning the update fails and undoes itself, which takes 20 minutes.", "solved_permanently", "Cleared the update cache and installed the update by hand.", 7, [new(60, 9, "aisha"), new(25, 8, "noah"), new(6, 9, "samuel")]),
        new("app-install", 4, "service-desk", "software", "installation", "portal", Laptop, "{0} won't install",
            "Installing {0} from the software centre stops at 80%.", "solved_permanently", "An earlier version was still running. Closed it and installed again.", 5,
            [new(79, 14, "diego", "The PDF editor"), new(38, 9, "mei", "The image editor")]),
        new("phone-mail", 3, "service-desk", "hardware", "peripheral", "phone", Phone, "No email on my work phone",
            "My phone stopped getting new mail this morning.", "user_guidance", "The password on the phone was the old one. Updated it together.", 1, [new(54, 11, "olivia"), new(20, 15, "tom")]),
        new("phone-screen", 4, "service-desk", "hardware", "peripheral", "walk_in", Phone, "Cracked screen on my work phone",
            "I dropped it. It works, but the glass is coming off.", "solved_permanently", "Screen replaced by the supplier.", 25, [new(29, 13, "kwame")]),
        new("printer-jam-old", 4, "service-desk", "hardware", "printer", "walk_in", "svc-print", "Printer on the {0} floor prints blank pages",
            "Every second page is empty.", "solved_permanently", "Replaced the drum.", 7, [new(81, 9, "lucia", "third"), new(34, 9, "tom", "ground")]),
        new("print-queue", 3, "service-desk", "hardware", "printer", "phone", "srv-print-01", "Nothing comes out of any printer",
            "All print jobs stay in the queue, for everyone in the office.", "solved_permanently", "The print service had stopped. Restarted it and set it to restart by itself.", 1.5, [new(28, 14, "olivia")]),
        new("phone-forward", 4, "service-desk", "software", "application_error", "portal", "svc-phone", "Desk phone forwards calls to the wrong person",
            "Calls to my number ring at a colleague's desk.", "solved_permanently", "The old forwarding rule was still active. Removed it.", 6, [new(43, 14, "diego")]),
        new("headset-noise", 4, "service-desk", "hardware", "peripheral", "chat", Laptop, "Crackling headset",
            "People on calls say they hear crackling.", "not_reproducible", "No crackling with the headset on two other laptops. Asked to report it again if it returns.", 6, [new(66, 13, "noah")]),
        new("reported-twice", 3, "service-desk", "email", "mailbox", "email", "svc-email", "Can't send email",
            "I can't send any email.", "duplicate", "Already reported by phone and solved there.", 1, [new(53, 15.5, "pedro")]),
        new("solved-itself", 4, "service-desk", "software", "performance", "portal", Laptop, "Everything is slow",
            "My laptop is slow today.", "cancelled", "Withdrawn by the requester: it went away after a restart.", 2, [new(31, 9, "emma")]),
    ];

    public static IEnumerable<SampleTicket> All(SampleDataSet data)
    {
        var turn = 0;
        foreach (var kind in Past)
        {
            for (var i = 0; i < kind.Times.Length; i++)
            {
                yield return ToTicket(data, kind, kind.Times[i], i, turn++);
            }
        }

        foreach (var ticket in Current(data))
        {
            yield return ticket;
        }
    }

    private static SampleTicket ToTicket(SampleDataSet data, Everyday kind, Time time, int index, int turn)
    {
        // Monitoring doesn't wait for Monday. Everyone else reports things at some odd minute of a working day.
        var hour = time.Hour + (turn * 17 % 50 / 60d);
        var raised = kind.Channel == "monitoring" || kind.Priority == 1 ? SampleHours.At(data, -time.Days, hour) : SampleHours.Workday(data, -time.Days, hour);
        var assignee = SampleFields.Member(kind.Group, turn, time.Requester);
        // Most are picked up within their response target, one in five a little later.
        var (started, resolved) = kind.Priority == 1
            ? (raised.AddMinutes(8), raised.AddHours(kind.Hours))
            : (SampleHours.AddWorking(raised, Math.Min(kind.Hours / 3, kind.Priority * (turn % 5 == 0 ? 0.7 : 0.45))), SampleHours.AddWorking(raised, kind.Hours));

        var fields = SampleFields.Itil(kind.Category, kind.Subcategory, kind.Channel, Math.Min(kind.Priority, 3), Math.Min(kind.Priority, 3)).With("severity", kind.Priority);
        List<SampleStep> steps = [new SampleEdit(started, SampleFields.Start(data, assignee))];
        if (kind.Priority == 1)
        {
            steps.Insert(0, new SampleEdit(raised.AddMinutes(5), new JsonObject { ["majorIncident"] = true }));
            steps.Add(new SampleNote(started.AddMinutes(20), "Public", "We know about this and are working on it. Next update within 30 minutes."));
        }

        steps.Add(new SampleEdit(resolved, SampleFields.End(kind.Code, kind.Resolution)));

        // As the sample automation rule does: a week to say it isn't fixed.
        steps.Add(new SampleEdit(resolved.AddDays(7), SampleFields.Status("closed")));

        return new SampleTicket(
            index == 0 ? kind.Key : $"{kind.Key}-{index + 1}", "incident",
            kind.Title.Replace("{0}", time.Detail, StringComparison.Ordinal), kind.Description.Replace("{0}", time.Detail, StringComparison.Ordinal),
            time.Requester, kind.Priority, kind.Group, Assignee: null, raised, fields, steps)
        {
            Affects = [kind.Affects is Laptop or Phone ? $"{kind.Affects}:{time.Requester}" : kind.Affects],
        };
    }

    /// <summary>What's going on when the data is loaded, whatever day that is.</summary>
    private static IEnumerable<SampleTicket> Current(SampleDataSet data)
    {
        var now = data.Now;
        SampleTicket Incident(string key, double hoursAgo, int priority, string group, string? assignee, string requester, JsonObject fields, string title, string description, string[] affects, params SampleStep[] steps)
        {
            var raised = now.AddHours(-hoursAgo);
            SampleStep[] start = assignee is null ? [] : [new SampleEdit(raised.AddMinutes(priority == 1 ? 8 : 40), SampleFields.Start(data, assignee))];
            return new(key, "incident", title, description, requester, priority, group, Assignee: null, raised, fields.With("severity", priority), [.. start, .. steps]) { Affects = affects };
        }

        SampleEdit Hold(double hoursAgo) => new(now.AddHours(-hoursAgo), SampleFields.Status("on_hold"));
        SampleNote Public(double hoursAgo, string body) => new(now.AddHours(-hoursAgo), "Public", body);
        SampleNote Internal(double hoursAgo, string body) => new(now.AddHours(-hoursAgo), "Internal", body);
        SampleEdit Resolve(double hoursAgo, string code, string notes) => new(now.AddHours(-hoursAgo), SampleFields.End(code, notes));

        return
        [
            Incident("vpn-outage", 2, 1, "network", "lead", "priya", SampleFields.Itil("network", "vpn", "phone", impact: 1, urgency: 1), "VPN unavailable for all remote staff",
                "Nobody working from home can connect to the VPN since this morning. The client times out.", ["svc-vpn", "vpn-gw-01"],
                new SampleEdit(now.AddHours(-1.8), new JsonObject { ["majorIncident"] = true }),
                Internal(1.6, "Gateway vpn-gw-01 at 100% CPU. Raised an emergency change to move part of the staff to the edge firewall."),
                Public(1.5, "We know about the VPN outage and are working on it. Next update within 30 minutes.")),
            Incident("vpn-disconnects", 75, 3, "network", "marek", "tom", SampleFields.Itil("network", "vpn", "email", impact: 3, urgency: 2), "VPN drops every 30 minutes",
                "My VPN connection drops roughly every half hour and I have to sign in again.", ["vpn-gw-01"],
                Resolve(70, "solved_workaround", "Reconnect workaround while the gateway capacity problem is fixed (see the linked problem).")),
            Incident("vpn-disconnects-2", 73, 3, "network", "marek", "ingrid", SampleFields.Itil("network", "vpn", "phone", impact: 3, urgency: 2), "VPN keeps disconnecting",
                "The VPN drops several times an hour today.", ["vpn-gw-01"],
                Resolve(71, "duplicate", "Same cause as the linked incident, where we keep track of it.")),
            Incident("payroll-slow", 5, 2, "applications", "agent", "sofia", SampleFields.Itil("software", "performance", "portal", impact: 2, urgency: 2), "Payroll screens take a minute to load",
                "Opening an employee record in payroll takes about a minute since this morning.", ["app-payroll", "db-payroll"],
                Public(3.2, "Thanks Sofia. Which screens are slow: all of them, or only employee records?"), Hold(3.1), Internal(3, "payroll-db shows long-running queries; waiting for the requester's answer.")),
            Incident("laptop-screen", 26, 4, "service-desk", null, "user", SampleFields.Itil("hardware", "laptop", "portal", impact: 3, urgency: 3), "Laptop screen flickering",
                "The screen on my laptop flickers when I move the lid.", ["laptop:user"]),
            Incident("password-locked", 50, 3, "service-desk", "agent", "daniel", SampleFields.Itil("access", "locked_account", "phone", impact: 3, urgency: 1), "Locked out after password change",
                "I changed my password this morning and now my account is locked.", ["svc-identity"],
                Resolve(48, "user_guidance", "Unlocked the account; the phone still had the old password saved."), new SampleEdit(now.AddHours(-24), SampleFields.Status("closed"))),
            Incident("website-down", 98, 1, "applications", "agent", "mei", SampleFields.Itil("software", "application_error", "monitoring", impact: 1, urgency: 1), "Public website returns error 502",
                "Monitoring: www.noetrum.test returned HTTP 502 for 5 minutes.", ["svc-website", "srv-web-01", "srv-web-02"],
                Resolve(96, "solved_permanently", "The CMS worker pool was exhausted; raised the limit and restarted it.")),
            Incident("printer-jam", 30, 4, "service-desk", null, "lucas", SampleFields.Itil("hardware", "printer", "walk_in", impact: 3, urgency: 3), "Second-floor printer keeps jamming",
                "The printer by the kitchen on the second floor jams on every other page.", ["svc-print"]),
            Incident("printer-jam-2", 74, 4, "service-desk", "ella", "anika", SampleFields.Itil("hardware", "printer", "portal", impact: 3, urgency: 3), "Paper jam on the second floor, again",
                "The printer by the kitchen jams with anything longer than ten pages.", ["svc-print"],
                Resolve(69, "solved_workaround", "Cleaned the rollers. It keeps coming back: see the linked problem.")),
            Incident("wifi-slow-calls", 3, 3, "service-desk", null, "ben", SampleFields.Itil("network", "wifi", "portal", impact: 3, urgency: 2), "Video calls stutter at reception",
                "Calls from the front desk freeze every few minutes since Monday.", ["ap-office-01"]),
            Incident("vendor-docking", 146, 4, "service-desk", "omar", "ingrid", SampleFields.Itil("hardware", "peripheral", "portal", impact: 3, urgency: 3), "Docking station doesn't charge the laptop",
                "The screen works but the battery keeps draining.", ["laptop:ingrid"],
                Public(121, "We've ordered a replacement power supply. It should arrive next week."), Hold(120.9), Internal(120.8, "Vendor case 00482913.")),
            Incident("invoice-pdf", 7, 3, "applications", "nina", "hannah", SampleFields.Itil("software", "application_error", "email", impact: 2, urgency: 3), "Invoices come out without the logo",
                "Since this morning invoices from the CRM have an empty box where our logo should be.", ["app-crm"]),
            Incident("finance-export", 27, 3, "applications", "chloe", "noah", SampleFields.Itil("software", "application_error", "portal", impact: 3, urgency: 2), "Finance report export stops halfway",
                "Exporting the cost centre report stops after a few hundred rows.", ["app-finance"],
                Internal(24, "Reproduced with the same filter. The export hits a two-minute limit; asked the vendor how to raise it.")),
            Incident("hr-letters", 52, 3, "applications", "elena", "olivia", SampleFields.Itil("software", "application_error", "email", impact: 3, urgency: 3), "HR letters use the old address",
                "Employment letters still show our previous office address.", ["app-hr"],
                Public(47, "The template belongs to the vendor. They will send a corrected one this week."), Hold(46.9)),
            Incident("leeds-printer", 29, 3, "service-desk", "ella", "zoe", SampleFields.Itil("hardware", "printer", "phone", impact: 3, urgency: 2), "Leeds printer is offline",
                "Nobody in Leeds can print since yesterday afternoon.", ["svc-print", "sw-leeds-01"],
                Internal(26, "The printer answers on its address. Checking the queue on srv-print-01.")),
            Incident("portal-login-customer", 6, 2, "applications", "elena", "henrik", SampleFields.Itil("software", "application_error", "phone", impact: 2, urgency: 2), "A customer can't sign in to the portal",
                "Alder Logistics gets 'account not found' for all five of their users.", ["app-portal"],
                Internal(4, "Their accounts were linked to the old company number. Comparing with the CRM.")),
            Incident("shared-drive-leeds", 23, 3, "server-team", "raj", "samuel", SampleFields.Itil("software", "performance", "portal", impact: 3, urgency: 2), "Opening files from Leeds is slow",
                "Large drawings take minutes to open from the Leeds office.", ["srv-file-02", "rt-wan-02"]),
            Incident("disk-predictive", 9, 3, "server-team", null, "viktor", SampleFields.Itil("hardware", "peripheral", "monitoring", impact: 3, urgency: 2), "Disk in srv-db-02 is about to fail",
                "Monitoring: disk 5 of srv-db-02 reports a predictive failure. The array is healthy.", ["srv-db-02"]),
            Incident("new-phone-mail", 4, 3, "service-desk", null, "emma", SampleFields.Itil("access", "password", "chat", impact: 3, urgency: 2), "Work email asks for a password on my phone",
                "Since this morning my phone asks for my password again and again.", ["phone:emma"]),
            Incident("mouse", 21, 4, "service-desk", null, "fatima", SampleFields.Itil("hardware", "peripheral", "portal", impact: 3, urgency: 3), "Mouse stops working after lunch",
                "The wireless mouse disconnects every afternoon.", ["laptop:fatima"]),
            Incident("teams-room", 1.5, 3, "service-desk", null, "manager", SampleFields.Itil("email", "meetings", "phone", impact: 3, urgency: 1), "Screen sharing doesn't work in the Aurora room",
                "The screen stays black when we share from the meeting room computer. The next meeting is this afternoon.", ["dt-0202"]),
            Incident("crm-phone-app", 45, 4, "applications", "agent", "kwame", SampleFields.Itil("software", "application_error", "portal", impact: 3, urgency: 3), "CRM app on my phone shows no customers",
                "The list is empty since the app updated itself.", ["app-crm", "phone:kwame"],
                Public(41, "Could you tell us the version shown under Settings, About?"), Hold(40.9)),
        ];
    }
}
