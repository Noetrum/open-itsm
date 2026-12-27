using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>
/// Sample changes, following change enablement as the seeded policies have it: normal changes are approved by the
/// team's approvers and then the CAB well before their window, emergency changes by the ECAB within minutes, and
/// standard changes are pre-authorised. Work starts in the planned window and never without the approval it needs.
/// </summary>
internal static class SampleChanges
{
    private const string Normal = "normal";
    private const string Standard = "standard";
    private const string Emergency = "emergency";

    /// <summary>Where a normal change's approval stands, for those that don't simply get approved.</summary>
    private enum Approval
    {
        Approved,

        /// <summary>Nobody from the team has decided yet.</summary>
        AwaitingTeam,

        /// <summary>The team approved it; the CAB hasn't decided yet.</summary>
        AwaitingCab,
        RejectedByTeam,
        RejectedByCab,

        /// <summary>Rejected by the team, reworked, and approved the second time.</summary>
        Reworked,

        /// <summary>Its plan changed after the team approved it, which voids that approval, so it was asked for again.</summary>
        Replanned,

        /// <summary>Cancelled by the requester while the CAB was still to decide.</summary>
        Withdrawn,
    }

    /// <param name="Window">When it's planned to start, in days from the load.</param>
    /// <param name="Start">The hour (UTC) it's planned to start.</param>
    /// <param name="Risk">1 (High) to 3 (Low), as is the impact.</param>
    private sealed record Plan(
        string Key, string Type, int Window, double Start, double Hours, string Group, string Requester, string Assignee, string Category, int Risk, int Impact, string[] Affects,
        string Title, string Description, string Implementation, string Backout, string Test)
    {
        /// <summary>How many days before the window it was raised.</summary>
        public int Lead { get; init; } = 10;

        public int Priority { get; init; } = 3;

        public Approval Approval { get; init; }

        /// <summary>What the approver said; required for rejections.</summary>
        public string? Comment { get; init; }

        /// <summary>The backout plan before it was reworked or replanned.</summary>
        public string? FirstBackout { get; init; }

        public string Code { get; init; } = "successful";

        public string Result { get; init; } = "Implemented and tested as planned.";
    }

    private static readonly Plan[] Normals =
    [
        // Done
        new("sso-upgrade", Normal, -72, 20, 2, "applications", "elena", "elena", "application", 2, 1, ["app-idp", "srv-idp-01", "srv-idp-02"], "Upgrade the sign-in service to 26.4",
            "Security fixes and support until the end of next year.", "Upgrade srv-idp-02, move traffic to it, then upgrade srv-idp-01.", "Move traffic back to the server that still runs the old release and restore the database.", "Sign in to email, the CRM and payroll with a test account on each server."),
        new("web-old-retire", Normal, -66, 19, 2, "server-team", "viktor", "viktor", "infrastructure", 3, 3, ["srv-old-web"], "Retire the old web server srv-old-web",
            "Nothing has used it since the website moved to two new servers.", "Take a last backup, shut it down, remove its DNS name and firewall rules.", "Start it again; it stays on the host for two weeks.", "Check the website and the monitoring for missing connections for a day.") { Result = "No connection has missed it. Removed after two weeks." },
        new("core-switch-firmware", Normal, -61, 21, 3, "network", "marek", "yuki", "network", 1, 1, ["sw-core-01", "sw-core-02"], "Update the core switches to 17.12",
            "The current release has a memory leak that forces a restart every few months.", "Update sw-core-02, check, move traffic to it, then update sw-core-01.", "Start the previous image, kept on both switches.", "Check every uplink, the hosts' network and the phones after each switch.")
            { Code = "successful_with_issues", Result = "Both run 17.12. One uplink needed its settings entered again, which took 20 minutes.", Priority = 2 },
        new("hr-release", Normal, -53, 18, 3, "applications", "chloe", "elena", "application", 2, 2, ["app-hr", "db-hr"], "Upgrade the HR system to 8.3",
            "New leave rules for next year.", "Back up the HR database, install 8.3 on srv-app-02 with the vendor, update the database, start the service.", "Restore the database and put 8.2 back.", "Book, approve and cancel leave with test accounts; compare balances of ten people."),
        new("portal-db-upgrade", Normal, -28, 19, 4, "server-team", "raj", "raj", "infrastructure", 1, 2, ["db-portal", "app-portal"], "Upgrade the customer portal database to PostgreSQL 17",
            "Version 15 leaks connections, which took the portal down.", "Stop the portal, upgrade in place, start the portal.", "Restore the snapshot taken before the upgrade.", "Run the portal's own checks and sign in as a test customer.")
            { Code = "backed_out", Result = "An extension the portal needs wasn't available for 17. Restored the snapshot within the window; tried again after installing it.", Priority = 2, Lead = 5 },
        new("remote-supplier", Normal, -40, 10, 2, "network", "omar", "omar", "security", 2, 3, ["fw-edge-01", "vpn-gw-01"], "Give the lift supplier remote access",
            "LiftCare repairs the lift control remotely.", "Create a time-limited VPN profile that reaches only the lift controller.", "Remove the VPN profile.", "The supplier connects with us watching and can reach nothing else.")
            { Approval = Approval.Reworked, Comment = "Remote desktop from the internet isn't acceptable. Use the VPN, for that one system, with an end date.", FirstBackout = "Remove the remote desktop rule from the firewall.", Lead = 12 },
        new("wan-provider", Normal, -36, 20, 3, "network", "marek", "marek", "network", 1, 1, ["rt-wan-01"], "Move the London internet line to the new provider",
            "Twice the capacity for the same price; the old contract ends this month.", "Connect the new line to rt-wan-01, move the routes, watch for an hour.", "Move the routes back to the old line, which stays active for two more weeks.", "Check the website, mail, VPN and phones from outside.") { Priority = 2 },
        new("host-memory", Normal, -31, 19, 3, "server-team", "viktor", "viktor", "infrastructure", 2, 2, ["hv-02"], "Add memory to hv-02",
            "Room for the test servers.", "Move all virtual servers to hv-01, shut hv-02 down, install the memory, start it and move them back.", "Take the new memory out again.", "Run the memory test for 30 minutes before moving anything back."),
        new("portal-db-upgrade-2", Normal, -19, 19, 4, "server-team", "raj", "raj", "infrastructure", 1, 2, ["db-portal", "app-portal"], "Upgrade the customer portal database to PostgreSQL 17, second attempt",
            "As before, now with the missing extension installed and a full rehearsal on the test system.", "Stop the portal, install the extension, upgrade in place, start the portal.", "Restore the snapshot taken before the upgrade.", "Run the portal's own checks and sign in as a test customer.") { Priority = 2, Result = "Upgraded in 50 minutes, without surprises.", Lead = 5 },
        new("crm-upgrade", Normal, -24, 19, 2, "applications", "agent", "agent", "application", 2, 2, ["app-crm"], "Move the CRM to release 2026.3",
            "The vendor stops supporting 2026.1 at the end of the quarter.", "The vendor upgrades our environment during the window; we check afterwards.", "The vendor restores the previous release, within two hours.", "Open a customer, a quote and an order; export a list.")
            { Code = "successful_with_issues", Result = "The release works, but existing sessions were rejected afterwards. See the linked problem." },
        new("guest-network", Normal, -18, 18, 2, "network", "yuki", "yuki", "network", 3, 3, ["svc-wifi", "fw-edge-01"], "Give guest Wi-Fi its own network",
            "So the staff profile can't be put on it by mistake, and visitors can't reach our systems.", "Create the guest network on the switches and firewall, then move the guest Wi-Fi to it.", "Put the guest Wi-Fi back on the current network.", "Connect as a visitor: the internet works, internal addresses don't.") { Lead = 7 },
        new("crm-patch", Normal, -12, 19, 1, "applications", "agent", "agent", "application", 3, 2, ["app-crm"], "Install CRM release 2026.3.1",
            "The vendor's fix for sessions that expire right after signing in.", "The vendor installs the patch during the window; we check afterwards.", "The vendor goes back to 2026.3.", "Sign in with a normal window in three browsers.") { Priority = 2, Lead = 5 },
        new("backup-cloud", Normal, -11, 18, 3, "server-team", "raj", "nina", "infrastructure", 3, 2, ["srv-backup-01", "cloud-backup"], "Keep a second copy of the backups in the cloud",
            "A copy outside our buildings, and room on the backup volume.", "Create the encrypted storage, connect the backup software, copy the last full set.", "Disconnect the cloud storage; local backups go on as they are.", "Restore a folder and a database from the cloud copy.") { Lead = 6 },
        new("mfa-everyone", Normal, -9, 9, 4, "applications", "chloe", "chloe", "security", 2, 1, ["app-idp"], "Ask everyone to approve sign-ins on their phone",
            "Only the VPN asks for it today.", "Turn it on per department, an hour apart, with the Service Desk standing by.", "Turn it off for the department that has trouble.", "Sign in from a laptop, a phone and outside the office.")
            { Code = "successful_with_issues", Result = "On for everyone. Eleven people needed help with a new phone.", Priority = 2 },
        new("intranet-release", Normal, -8, 18, 1, "applications", "elena", "nina", "application", 3, 3, ["app-intranet"], "Intranet release with the new search",
            "Better results, and pages in French.", "Deploy the release to srv-app-03 and rebuild the search index.", "Deploy the previous release.", "Search for ten common words and compare with the test system."),
        new("leeds-wifi", Normal, -5, 17, 3, "network", "marek", "yuki", "network", 3, 3, ["ap-leeds-01", "ap-leeds-02"], "Replace the access points in Leeds",
            "The old ones are out of support and too weak for the meeting room.", "Hang the two new access points, move the network names to them, take the old ones down.", "Put the old access points back.", "Walk through the office with a call running."),
        new("portal-release", Normal, -4, 18, 2, "applications", "elena", "elena", "application", 2, 2, ["app-portal"], "Customer portal release 3.8",
            "Lets customers change their own delivery addresses.", "Deploy to srv-portal-02, check, then srv-portal-01.", "Deploy 3.7 again; the database doesn't change.", "Sign in as a test customer, change an address and place an order.")
            { Code = "backed_out", Result = "New addresses weren't sent to the CRM. Went back to 3.7; the vendor is looking into it." },

        // Rejected or withdrawn
        new("payroll-db-access", Normal, -50, 10, 1, "server-team", "nina", "nina", "security", 1, 2, ["db-payroll"], "Give developers write access to the payroll database",
            "To correct data faster when payroll reports an error.", "Add the developer group to the database's write role.", "Remove the group from the role.", "Connect as a developer.")
            { Approval = Approval.RejectedByTeam, Comment = "Salaries are in there. Corrections go through payroll itself, where they're logged." },
        new("cdn-switch", Normal, -14, 19, 3, "applications", "chloe", "elena", "infrastructure", 2, 2, ["cloud-cdn", "svc-website"], "Move the website to another content delivery provider",
            "Slightly cheaper.", "Set up the new provider, then change the DNS records.", "Change the DNS records back.", "Load the site from five countries.")
            { Approval = Approval.Withdrawn, Result = "Withdrawn: the current provider matched the price." },

        // Under way or coming up
        new("payroll-reports", Normal, 1, 18, 2, "applications", "elena", "elena", "application", 3, 3, ["app-finance", "db-finance"], "Add last year's figures to Finance reporting",
            "For comparisons at year-end.", "Import last year's figures overnight and publish the new report pages.", "Remove the imported year.", "Compare the totals with the annual report.") { Lead = 13 },
        new("key-rotation", Normal, 2, 9, 2, "applications", "chloe", "chloe", "security", 2, 2, ["cloud-keyvault", "app-portal"], "Replace the portal's keys and move them to the key vault",
            "They're three years old and kept in a settings file.", "Create new keys in the vault, point the portal at them, delete the old ones after a day.", "Point the portal at the old keys, which stay valid for a day.", "Sign in as a test customer and download an invoice.") { Lead = 12 },
        new("dr-patching", Normal, 4, 18, 3, "server-team", "raj", "viktor", "infrastructure", 3, 3, ["srv-dr-01", "hv-dr-01"], "Update the disaster recovery site and rehearse a failover",
            "Twice a year, and before the year-end freeze.", "Update both systems, copy last night's backup, start payroll there for an hour.", "Shut the rehearsal down; production isn't touched.", "Finance opens three employee records on the recovery system.") { Lead = 15 },
        new("firewall-upgrade", Normal, 6, 22, 2, "network", "lead", "yuki", "security", 2, 2, ["fw-edge-01", "fw-edge-02"], "Upgrade edge firewall firmware to 7.6",
            "Vendor security advisory: upgrade the edge firewalls from 7.4.5 to 7.6.1.", "Back up the configuration, upgrade the standby unit, switch over, then upgrade the other.", "Boot the previous firmware image from the backup partition and restore the configuration.", "Check VPN, website and mail traffic through the firewall after each restart.")
            { Lead = 14, Priority = 2, Comment = "Good that the standby goes first." },
        new("phone-system", Normal, 8, 19, 3, "applications", "chloe", "agent", "application", 2, 2, ["app-phone", "srv-phone-01"], "Upgrade the phone system",
            "Voicemail as email, and support for the new desk phones.", "Back up srv-phone-01, install the release, restart the phones floor by floor.", "Restore srv-phone-01 from the backup.", "Call in, out, between floors and to an emergency test number.") { Lead = 17 },
        new("windows-rollout", Normal, 12, 9, 8, "service-desk", "grace", "omar", "end_user", 2, 1, ["laptop:user", "laptop:sofia", "laptop:daniel"], "Move all laptops to Windows 11 25H2",
            "Support for the current release ends next year.", "Ten pilot laptops first, then thirty a day; people choose their moment within two days.", "Go back from the settings menu, possible for ten days.", "VPN, printing, the finance software and drawing programs on the pilot laptops.") { Lead = 24, Priority = 2 },
        new("hr-database-move", Normal, 14, 18, 4, "server-team", "viktor", "raj", "infrastructure", 1, 2, ["db-hr", "srv-db-02"], "Move the HR database to the cloud",
            "To free capacity on srv-db-02.", "Copy the database, stop the HR system, copy the last changes, point it at the new database.", "Point the HR system at the old database.", "Book and approve leave with test accounts.")
            { Lead = 21, Approval = Approval.RejectedByCab, Comment = "Not in December: HR closes the year in that window. Also add where the data will be stored, for the privacy officer." },
        new("vpn-capacity", Normal, 9, 20, 3, "network", "lead", "yuki", "network", 2, 2, ["vpn-gw-01", "vpn-gw-02"], "Add a second VPN gateway",
            "Install a second gateway and share remote access between the two.", "1. Rack and cable vpn-gw-02. 2. Apply the gateway configuration. 3. Add both gateways to the load balancer pool.", "Remove vpn-gw-02 from the pool; vpn-gw-01 keeps serving all users.", "Connect test users through each gateway; check failover by disabling one.")
            { Lead = 11, Priority = 2, Approval = Approval.AwaitingCab, Comment = "Please keep the old configuration at hand." },
        new("payroll-upgrade", Normal, 13, 18, 4, "applications", "agent", "elena", "application", 2, 2, ["app-payroll", "db-payroll"], "Upgrade payroll to 12.5",
            "Quarterly vendor release with the new tax tables, and faster screens.", "Back up payroll-db, install 12.5 on srv-app-01, run the database update, start the service.", "Restore payroll-db from the backup and put 12.4 back.", "Calculate last month's payroll again on the test system and compare; then a smoke test in production.")
            { Lead = 18, Approval = Approval.AwaitingCab },
        new("office-switches", Normal, 16, 18, 3, "network", "yuki", "omar", "network", 2, 2, ["sw-office-01", "ap-office-01", "ap-office-02"], "Replace the second-floor switch",
            "The current one can't give the access points full power, so Wi-Fi drops when it's busy.", "Prepare the new switch with the same settings, swap it, move the cables port by port.", "Put the old switch back.", "Check every access point, desk phone and printer on the floor.")
            { Lead = 18, Approval = Approval.AwaitingTeam },
        new("crm-link", Normal, 15, 18, 2, "applications", "elena", "chloe", "application", 2, 2, ["app-crm", "app-portal"], "Send portal orders to the CRM straight away",
            "They're copied once a night now.", "Turn on the link on the test system for a week, then in production.", "Turn the link off and run the nightly copy by hand once.", "Place an order as a test customer and find it in the CRM within a minute.")
            { Lead = 20, Approval = Approval.Replanned, FirstBackout = "Turn the link off." },
        new("portal-sso", Normal, 20, 18, 3, "applications", "chloe", "elena", "security", 2, 2, ["app-portal", "app-idp"], "Let large customers use their own sign-in for the portal",
            "Three customers ask for it in their contracts.", "Add the first customer as a trusted sign-in, test with their IT, then the other two.", "Remove the trusted sign-in; passwords keep working.", "Two people from each customer sign in and see only their own orders.") { Lead = 21, Approval = Approval.AwaitingTeam },
    ];

    /// <param name="After">Hours after the incident it's for was reported.</param>
    private sealed record Urgent(
        string Key, string Incident, double After, double Hours, string Group, string Requester, string Assignee, string Category, string[] Affects,
        string Title, string Description, string Implementation, string Backout, string Test, string Result);

    private static readonly Urgent[] Emergencies =
    [
        new("sso-restart", "sso-down", 0.3, 0.5, "applications", "elena", "elena", "application", ["app-idp", "srv-idp-01", "srv-idp-02"], "Restart both sign-in servers with more memory",
            "Nobody can sign in; both servers are out of memory.", "Give each server 16 GB instead of 8 and restart them one after the other.", "Set the memory back to 8 GB.", "Sign in to email and payroll.", "Sign-in works again since the second restart."),
        new("portal-db-failover", "portal-down", 0.4, 0.75, "server-team", "raj", "viktor", "infrastructure", ["db-portal", "srv-portal-02"], "Fail the customer portal over to its second server",
            "The portal refuses all visitors because its database has no connections left.", "Stop srv-portal-01, end its connections, send all traffic to srv-portal-02.", "Send the traffic back to srv-portal-01.", "Open the portal from outside and place a test order.", "The portal is back; connections are watched until the lasting fix."),
        new("files-volume", "files-full", 0.5, 1, "server-team", "viktor", "raj", "infrastructure", ["srv-file-01"], "Extend the team share by 500 GB",
            "Nobody can save files on the team share.", "Add 500 GB from the storage reserve to the volume, while it's in use.", "None needed: the volume can stay larger.", "Save a large file on the T: drive.", "Extended without interrupting anyone."),
        new("website-cert-renewal", "website-cert", 0.3, 0.75, "applications", "chloe", "agent", "security", ["cert-website", "lb-web-01"], "Renew the website certificate",
            "The certificate expired, so browsers warn every visitor.", "Request a new certificate, install it on lb-web-01 and turn on automatic renewal.", "None: the current certificate is of no use.", "Open the site in three browsers and check the date.", "New certificate installed; it now renews itself."),
        new("website-pool", "website-down", 0.4, 0.5, "applications", "elena", "agent", "application", ["app-cms", "srv-web-01", "srv-web-02"], "Raise the website's worker limit",
            "All workers are busy, so visitors get an error.", "Raise the limit from 10 to 40 on both servers and restart the CMS.", "Set the limit back to 10.", "Load the ten busiest pages.", "No errors since the restart."),
    ];

    /// <summary>Repeated, low-risk work done the same way every time, so it's pre-authorised.</summary>
    private static readonly Plan[] Standards =
    [
        .. Patching(),
        new("web-server-added", Standard, -16, 20, 2, "server-team", "nina", "nina", "infrastructure", 3, 2, ["srv-web-02", "lb-web-01"], "Add a second web server for the website",
            "Bring srv-web-02 into service behind lb-web-01.", "Install srv-web-02 from the standard image, deploy the site, add it to the pool.", "Remove srv-web-02 from the pool.", "Open the site through each server; check the load balancer's health page.") { Result = "Both servers take traffic." },
        Certificate("cert-payroll-renewal", -60, "payroll", "cert-payroll", "agent"),
        Certificate("cert-sso-renewal", -39, "the sign-in service", "cert-sso", "chloe"),
        Certificate("cert-portal-renewal", -13, "the customer portal", "cert-portal", "nina"),
        Certificate("cert-vpn-renewal", 10, "the VPN gateway", "cert-vpn", "elena"),
        FirewallRule("rule-sensors", -74, "Let the Leeds sensors send data to srv-file-02", "fw-leeds-01", "yuki"),
        FirewallRule("rule-backup", -20, "Let srv-backup-01 reach the cloud storage", "fw-edge-01", "omar"),
        FirewallRule("rule-monitoring", -47, "Let srv-mon-01 watch the Leeds office", "fw-leeds-01", "marek"),
        FirewallRule("rule-phones", 3, "Let the new desk phones reach srv-phone-01", "fw-edge-01", "yuki"),
        Image("image-october", -69, "omar"),
        Image("image-november", -38, "ella"),
        Image("image-december", -9, "omar"),
        Image("image-next", 19, "ella"),
        TaxTables("tax-october", -68),
        TaxTables("tax-november", -34),
        TaxTables("tax-december", -6),
        new("disk-mon", Standard, -48, 8, 1, "server-team", "viktor", "viktor", "infrastructure", 3, 3, ["srv-mon-01"], "Add 200 GB to srv-mon-01", "The data volume is almost full.",
            "Extend the virtual disk and the volume while the server runs.", "None needed: the volume can stay larger.", "Check the free space and that metrics keep arriving."),
        new("switch-ports-3", Standard, -28, 17, 2, "network", "omar", "omar", "network", 3, 3, ["sw-office-02"], "Prepare 12 switch ports for the new desks on the third floor", "Operations gets twelve new desks.",
            "Set the ports to the office profile and label them.", "Set the ports back to disabled.", "Connect a laptop and a phone to each desk."),
        new("dns-provider", Standard, -58, 9, 1, "network", "yuki", "yuki", "network", 3, 3, ["srv-dc-01", "srv-dc-02"], "Remove a retired external DNS server", "It made internal names resolve slowly.",
            "Take the address off the forwarding list on both domain controllers.", "Add the address again.", "Look up internal and external names on both servers.") { Lead = 1 },
        new("printer-driver", Standard, -26, 18, 1, "service-desk", "grace", "ella", "end_user", 3, 3, ["srv-print-01", "app-print"], "Install the new printer driver on srv-print-01", "Fixes blank pages from the PDF editor.",
            "Add the new driver next to the old one, then move the printers to it.", "Move the printers back to the old driver.", "Print a drawing, a spreadsheet and a PDF.")
            { Code = "unsuccessful", Result = "The driver crashed the print service. Moved back to the old driver; the supplier has the crash report." },
    ];

    private static IEnumerable<Plan> Patching()
    {
        (string Key, string What, string[] Servers, int Day, string Assignee)[] batches =
        [
            ("web", "web and portal servers", ["srv-web-01", "srv-portal-01", "srv-portal-02"], 0, "nina"),
            ("app", "application servers", ["srv-app-01", "srv-app-02", "srv-app-03"], 1, "viktor"),
            ("db", "database servers", ["srv-db-01", "srv-db-02"], 2, "agent"),
            ("infra", "file, print and domain servers", ["srv-file-01", "srv-print-01", "srv-dc-01", "srv-dc-02"], 5, "raj"),
        ];

        // Every four weeks: three rounds done, one to come.
        foreach (var (round, start) in new[] { -80, -52, -24, 5 }.Select((s, i) => (i + 1, s)))
        {
            foreach (var (key, what, servers, day, assignee) in batches)
            {
                yield return new Plan($"patch-{key}-{round}", Standard, start + day, 20, 2.5, "server-team", assignee, assignee, "infrastructure", 3, 3, servers, $"Monthly patching: {what}",
                    $"The month's operating system updates for {string.Join(", ", servers)}.", "One server at a time: take a snapshot, install the approved updates, restart, check, go on to the next.",
                    "Go back to the snapshot.", "Services started, no new alerts, and the applications on them open.")
                { Lead = 6, Result = $"{servers.Length} servers up to date." };
            }
        }
    }

    private static Plan Certificate(string key, int window, string what, string certificate, string assignee) =>
        new(key, Standard, window, 8, 1, "applications", assignee, assignee, "security", 3, 3, [certificate], $"Renew the certificate of {what}", "It expires within six weeks.",
            "Request the renewal, install it and restart the service that uses it.", "Put the current certificate back; it's still valid.", "Open the page in a browser and check the new end date.")
        { Lead = 4, Result = "Renewed for another year." };

    private static Plan FirewallRule(string key, int window, string what, string firewall, string assignee) =>
        new(key, Standard, window, 17, 0.5, "network", assignee, assignee, "network", 3, 3, [firewall], what, "Internal traffic only, from one address to one address and port.",
            "Add the rule from the standard template.", "Remove the rule.", "Test the connection, and that the neighbouring port stays closed.")
        { Lead = 2, Result = "Rule added and tested." };

    private static Plan Image(string key, int window, string assignee) =>
        new(key, Standard, window, 10, 3, "service-desk", assignee, assignee, "end_user", 3, 3, ["lt-0201"], "Update the standard laptop image", "The month's updates, so new laptops don't start with an hour of installing.",
            "Build the image, install it on the spare laptop, publish it.", "Publish last month's image again.", "Sign in, VPN, printing and the office programs on the spare laptop.")
        { Lead = 3 };

    private static Plan TaxTables(string key, int window) =>
        new(key, Standard, window, 18, 1, "applications", "agent", "agent", "application", 3, 2, ["app-payroll"], "Load the month's payroll tables", "Tax and insurance tables from the vendor, before the pay run.",
            "Load the file on the test system, compare ten payslips, then load it in production.", "Load last month's file again.", "Calculate ten payslips and compare them with the test system.")
        { Lead = 3, Result = "Loaded; the ten payslips match." };

    public static IEnumerable<SampleTicket> All(SampleDataSet data)
    {
        var incidents = SampleIncidents.All(data).ToDictionary(i => i.Key, i => i.Raised, StringComparer.Ordinal);
        return
        [
            .. Normals.Select(p => ToNormal(data, p)),
            .. Emergencies.Select(e => ToEmergency(e, incidents[e.Incident])),
            .. Standards.Select(p => ToStandard(data, p)),
            .. Current(data),
        ];
    }

    private static SampleTicket ToNormal(SampleDataSet data, Plan p)
    {
        var window = SampleHours.At(data, p.Window, p.Start);
        var raised = SampleHours.Workday(data, p.Window - p.Lead, 9);
        List<SampleStep> steps = [];
        var at = SampleHours.AddWorking(raised, 2);

        // Asks for approval, then has the team decide it.
        void Ask(string? comment, double teamAfter, ApprovalVerdict? team, string? teamComment)
        {
            steps.Add(new SampleApprovalRequest(at, comment));
            if (team is { } verdict)
            {
                at = SampleHours.AddWorking(at, teamAfter);
                steps.Add(new SampleDecision(at, verdict, teamComment));
            }
        }

        var backout = p.Backout;
        if (p.Approval is Approval.Reworked or Approval.Replanned)
        {
            var reworked = p.Approval == Approval.Reworked;
            backout = p.FirstBackout ?? throw new InvalidOperationException($"Sample change '{p.Key}' needs its first backout plan.");
            Ask(comment: null, 4, reworked ? ApprovalVerdict.Rejected : ApprovalVerdict.Approved, reworked ? p.Comment : null);
            at = SampleHours.AddWorking(at, 2);
            steps.Add(new SampleEdit(at, new JsonObject { ["backoutPlan"] = p.Backout }));
            at = SampleHours.AddWorking(at, 0.5);
            Ask("Changed as discussed; please look at it again.", 3, ApprovalVerdict.Approved, null);
        }
        else
        {
            Ask(comment: null, 6, p.Approval switch
            {
                Approval.AwaitingTeam => null,
                Approval.RejectedByTeam => ApprovalVerdict.Rejected,
                _ => ApprovalVerdict.Approved,
            }, p.Approval == Approval.RejectedByCab ? null : p.Comment);
        }

        at = SampleHours.AddWorking(at, 10);
        switch (p.Approval)
        {
            case Approval.RejectedByTeam:
                steps.Add(new SampleEdit(at, SampleFields.End("cancelled", "Not approved, and there's a better way.", "closed")));
                break;
            case Approval.RejectedByCab:
                steps.Add(new SampleDecision(at, ApprovalVerdict.Rejected, p.Comment));
                break;
            case Approval.Withdrawn:
                steps.Add(new SampleEdit(at, SampleFields.End("cancelled", p.Result, "closed")));
                break;
            case Approval.Approved or Approval.Reworked or Approval.Replanned:
                steps.Add(new SampleDecision(at, ApprovalVerdict.Approved));
                if (at >= window)
                {
                    throw new InvalidOperationException($"Sample change '{p.Key}' would be approved after its window opens.");
                }

                steps.AddRange(Work(window, p.Hours, p.Code, p.Result));
                break;
            default:
                break;
        }

        return ToTicket(p, raised, window, backout, steps);
    }

    private static SampleTicket ToStandard(SampleDataSet data, Plan p)
    {
        var window = SampleHours.At(data, p.Window, p.Start);
        var raised = SampleHours.Workday(data, p.Window - p.Lead, 9.5);

        // Not planned yet when the data is loaded: raise it the working day before instead.
        raised = raised > data.Now ? SampleHours.Workday(data, -1, 9.5) : raised;
        return ToTicket(p, raised, window, p.Backout, [.. Work(window, p.Hours, p.Code, p.Result)]);
    }

    private static SampleTicket ToEmergency(Urgent e, DateTimeOffset reported)
    {
        var raised = reported.AddHours(e.After);
        var window = raised.AddMinutes(20);
        var plan = new Plan(e.Key, Emergency, 0, 0, e.Hours, e.Group, e.Requester, e.Assignee, e.Category, 2, 1, e.Affects, e.Title, e.Description, e.Implementation, e.Backout, e.Test) { Priority = 1 };
        return ToTicket(plan, raised, window, e.Backout,
        [
            new SampleApprovalRequest(raised.AddMinutes(2), "Needed now, see the incident."),
            new SampleDecision(raised.AddMinutes(14), ApprovalVerdict.Approved, "Go ahead."),
            .. Work(window, e.Hours, "successful", e.Result),
        ]);
    }

    /// <summary>Under way, or being decided, whatever day the data is loaded.</summary>
    private static SampleTicket[] Current(SampleDataSet data)
    {
        var now = data.Now;
        var patching = new Plan("db-patching", Standard, 0, 0, 2, "server-team", "agent", "agent", "infrastructure", 3, 3, ["srv-db-01"], "Extra restart of srv-db-01 after patching",
            "An update from the monthly round needs a second restart.", "Stop payroll-db, restart, start payroll-db.", "Go back to the snapshot of the monthly round.", "Check payroll-db accepts connections after the restart.");
        var firmware = new Plan("storage-firmware", Normal, 0, 0, 4, "server-team", "raj", "viktor", "infrastructure", 2, 2, ["hv-01"], "Update the storage controller of hv-01",
            "The supplier advises it after failures elsewhere.", "Move the virtual servers to hv-02, update the controller, restart, move them back.", "Install the previous controller firmware.", "Check the disks and run the supplier's test before moving anything back.");
        var failover = new Plan("vpn-failover", Emergency, 0, 0, 1, "network", "lead", "marek", "network", 2, 1, ["vpn-gw-01", "fw-edge-01"], "Move half of the VPN users to the edge firewall",
            "vpn-gw-01 is at its limit and nobody can connect.", "Turn on remote access on fw-edge-01 and send the London staff there.", "Turn remote access off on fw-edge-01.", "Connect from outside through each of the two.")
        { Priority = 1 };

        var firmwareRaised = SampleHours.AddWorking(now.AddDays(-9), 0);
        var firmwareAsked = SampleHours.AddWorking(firmwareRaised, 2);
        var firmwareTeam = SampleHours.AddWorking(firmwareAsked, 6);
        return
        [
            ToTicket(patching, now.AddHours(-6), now.AddHours(-1), patching.Backout, [.. Work(now.AddHours(-1), patching.Hours, patching.Code, patching.Result)]),
            ToTicket(firmware, firmwareRaised, now.AddHours(-2), firmware.Backout,
            [
                new SampleApprovalRequest(firmwareAsked), new SampleDecision(firmwareTeam, ApprovalVerdict.Approved), new SampleDecision(SampleHours.AddWorking(firmwareTeam, 10), ApprovalVerdict.Approved),
                .. Work(now.AddHours(-2), firmware.Hours, firmware.Code, firmware.Result),
            ]),
            ToTicket(failover, now.AddHours(-1.5), now.AddHours(0.5), failover.Backout, [new SampleApprovalRequest(now.AddHours(-1.4), "Needed now: nobody at home can work.")]),
        ];
    }

    /// <summary>Starts just after the window opens, ends inside it, and is closed after a day's review.</summary>
    private static SampleStep[] Work(DateTimeOffset window, double hours, string code, string result)
    {
        var done = window.AddHours(hours * 0.8);
        return
        [
            new SampleEdit(window.AddMinutes(3), SampleFields.Status("in_progress")),
            new SampleEdit(done, SampleFields.End(code, result)),
            new SampleEdit(SampleHours.AddWorking(done, 10), SampleFields.Status("closed")),
        ];
    }

    private static SampleTicket ToTicket(Plan p, DateTimeOffset raised, DateTimeOffset window, string backout, IReadOnlyList<SampleStep> steps) =>
        new(p.Key, "change", p.Title, p.Description, p.Requester, p.Priority, p.Group, p.Assignee, raised,
            new JsonObject
            {
                ["category"] = p.Category,
                ["changeType"] = p.Type,
                ["risk"] = p.Risk,
                ["impact"] = p.Impact,
                ["plannedStartAt"] = SampleHours.Iso(window),
                ["plannedEndAt"] = SampleHours.Iso(window.AddHours(p.Hours)),
                ["implementationPlan"] = p.Implementation,
                ["backoutPlan"] = backout,
                ["testPlan"] = p.Test,
            },
            steps)
        { Affects = p.Affects };
}
