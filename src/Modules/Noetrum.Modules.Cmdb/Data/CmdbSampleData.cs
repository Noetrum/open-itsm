using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Persistence.Auditing;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Cmdb.Data;

/// <summary>
/// A service-based CMDB: business services with the applications, databases, servers, network gear, cloud resources and
/// certificates behind them, in a London data centre, an office, a Leeds branch and a recovery site, plus everyone's
/// laptops and phones. Extension values use the built-in configuration item fields and are validated like anyone's.
/// </summary>
internal sealed class CmdbSampleData(CmdbDbContext db, CmdbService cmdb, TimeProvider timeProvider) : ISampleDataLoader
{
    private const string London = "London DC";
    private const string Office = "London office";
    private const string Leeds = "Leeds office";
    private const string Recovery = "Recovery site, Manchester";
    private const string Cloud = "Cloud (EU West)";
    private const string Ubuntu = "Ubuntu Server";
    private const string Windows = "Windows Server";

    internal sealed record SampleItem(string Key, string TypeKey, string Name, string Description, string SupportGroup, CiStatus Status, Func<SampleDataSet, JsonObject> Ext);

    private static SampleItem[] Items =>
    [
        Service("svc-email", "Email", "Company email and calendars.", "applications", "manager", "24x7"),
        Service("svc-payroll", "Payroll", "Monthly payroll and payslips.", "applications", "priya", "Weekdays 08:00-18:00"),
        Service("svc-vpn", "Remote access (VPN)", "Lets staff reach internal systems from home.", "network", "manager", "24x7"),
        Service("svc-website", "Public website", "www.noetrum.test, the company's public site.", "applications", "mei", "24x7", customerFacing: true),
        Service("svc-files", "File storage", "Team and personal file shares.", "server-team", "manager", "24x7"),
        Service("svc-crm", "Customer relationship management", "Customer records, quotes and orders.", "applications", "hannah", "Weekdays 08:00-18:00"),
        Service("svc-wifi", "Office Wi-Fi", "Staff and guest wireless networks.", "network", "manager", "24x7"),
        Service("svc-identity", "Sign-in", "One account for every system, with approval on the phone.", "applications", "manager", "24x7"),
        Service("svc-portal", "Customer portal", "Where customers order and follow their deliveries.", "applications", "hannah", "24x7", customerFacing: true),
        Service("svc-hr", "Human resources", "Contracts, leave and absence.", "applications", "olivia", "Weekdays 08:00-18:00"),
        Service("svc-finance", "Finance reporting", "Reports and forecasts for finance and budget owners.", "applications", "priya", "Weekdays 08:00-18:00"),
        Service("svc-intranet", "Intranet", "News, policies and how-to pages.", "applications", "olivia", "Weekdays 08:00-18:00"),
        Service("svc-print", "Printing", "Printers in the London and Leeds offices.", "service-desk", "manager", "Weekdays 08:00-18:00"),
        Service("svc-phone", "Telephony", "Desk phones, voicemail and the switchboard.", "applications", "olivia", "24x7"),
        Service("svc-backup", "Backup and restore", "Nightly backups of servers, databases and files.", "server-team", "manager", "24x7"),
        Service("svc-monitoring", "Monitoring", "Watches servers, networks and applications, and warns the teams.", "server-team", "manager", "24x7"),

        App("app-mail", "Mail server", "Hosted mail platform.", "tier_2", "manager", Cloud, "Contoso", "2026.1", null, "confidential"),
        App("app-payroll", "Payroll application", "Runs payroll calculations and payslips.", "tier_1", "priya", London, "Fabrikam", "12.4", "https://payroll.noetrum.test", "restricted", rto: 240, rpo: 15),
        App("app-cms", "Website CMS", "Content management for the public website.", "tier_2", "mei", London, "Open source", "6.2", "https://www.noetrum.test", "public"),
        App("app-crm", "CRM", "Hosted customer records.", "tier_2", "hannah", Cloud, "Northwind", "2026.3.1", "https://crm.noetrum.test", "confidential", rto: 480, rpo: 60),
        App("app-idp", "Sign-in service", "Single sign-on for every application.", "tier_1", "manager", London, "Open source", "26.4", "https://sso.noetrum.test", "restricted", rto: 60, rpo: 15),
        App("app-portal", "Customer portal application", "Orders, invoices and delivery tracking for customers.", "tier_1", "hannah", London, "Adatum", "3.7", "https://portal.noetrum.test", "confidential", rto: 60, rpo: 15),
        App("app-hr", "HR system", "Contracts, leave and absence records.", "tier_2", "olivia", London, "PeopleSoftware", "8.3", "https://hr.noetrum.test", "restricted", rto: 480, rpo: 60),
        App("app-finance", "Finance reporting application", "Cost centre reports and forecasts.", "tier_2", "priya", London, "Litware", "5.2", "https://reports.noetrum.test", "confidential", rto: 480, rpo: 1440),
        App("app-intranet", "Intranet application", "Pages, news and search.", "tier_3", "olivia", London, "Open source", "11.1", "https://intranet.noetrum.test", "internal"),
        App("app-print", "Print management", "Print queues, drivers and page counts.", "tier_3", "manager", London, "Contoso", "24.0", null, "internal"),
        App("app-phone", "Phone system", "Calls, voicemail and the switchboard.", "tier_2", "olivia", London, "Fabrikam", "15.2", null, "internal", rto: 120, rpo: 1440),
        App("app-backup", "Backup software", "Schedules, runs and restores backups.", "tier_2", "manager", London, "Contoso", "12.1", null, "restricted"),
        App("app-monitoring", "Monitoring application", "Checks, metrics and alerts.", "tier_3", "manager", London, "Open source", "3.1", "https://monitoring.noetrum.test", "internal"),
        App("app-payroll-test", "Payroll application (test)", "Where payroll releases are tried first.", "tier_4", "priya", London, "Fabrikam", "12.5", "https://payroll-test.noetrum.test", "internal", environment: "test"),
        App("app-portal-test", "Customer portal (test)", "Where portal releases are tried first.", "tier_4", "hannah", London, "Adatum", "3.8", "https://portal-test.noetrum.test", "internal", environment: "test"),
        App("app-hr-test", "HR system (test)", "Where HR releases are tried first.", "tier_4", "olivia", London, "PeopleSoftware", "8.3", "https://hr-test.noetrum.test", "internal", environment: "test"),
        new("app-timesheets", "application", "Timesheets", "Replaced by leave and absence in the HR system.", "applications", CiStatus.Retired,
            d => Common(d, "production", "tier_3", "olivia", London, stage: "disposed").With("vendor", "Tailspin").With("version", "4.0").With("retired_on", Date(d, -200)).With("in_service_on", Date(d, -2900))),

        Database("db-payroll", "payroll-db", "Payroll database.", "tier_1", "priya", London, "17.2", "restricted"),
        Database("db-cms", "cms-db", "Website content database.", "tier_2", "mei", London, "16.6", "public"),
        Database("db-idp", "idp-db", "Accounts and sessions of the sign-in service.", "tier_1", "manager", London, "17.2", "restricted"),
        Database("db-portal", "portal-db", "Customer portal database.", "tier_1", "hannah", London, "17.2", "confidential"),
        Database("db-hr", "hr-db", "HR database.", "tier_2", "olivia", London, "16.6", "restricted"),
        Database("db-finance", "reports-db", "Figures imported every night for reporting.", "tier_2", "priya", London, "16.6", "confidential"),
        Database("db-intranet", "intranet-db", "Intranet pages.", "tier_3", "olivia", London, "16.6", "internal"),
        Database("db-payroll-test", "payroll-test-db", "Made-up payroll data for testing.", "tier_4", "priya", London, "17.2", "internal", environment: "test"),
        Database("db-portal-test", "portal-test-db", "Made-up customers for testing.", "tier_4", "hannah", London, "17.2", "internal", environment: "test"),

        Virtual("srv-app-01", "Application server for payroll.", "tier_1", Ubuntu, "24.04 LTS", "10.10.1.11", cpus: 8, memoryGb: 32),
        Virtual("srv-app-02", "Application server for HR and finance reporting.", "tier_2", Ubuntu, "24.04 LTS", "10.10.1.12", cpus: 8, memoryGb: 32),
        Virtual("srv-app-03", "Application server for the intranet.", "tier_3", Ubuntu, "24.04 LTS", "10.10.1.13", cpus: 4, memoryGb: 16),
        Virtual("srv-web-01", "Web server for the public website.", "tier_2", "Debian", "13", "10.10.2.11", cpus: 4, memoryGb: 16),
        Virtual("srv-web-02", "Second web server for the public website.", "tier_2", "Debian", "13", "10.10.2.12", cpus: 4, memoryGb: 16, inServiceDays: -16),
        Virtual("srv-portal-01", "Web server for the customer portal.", "tier_1", "Debian", "13", "10.10.2.21", cpus: 8, memoryGb: 32),
        Virtual("srv-portal-02", "Second web server for the customer portal.", "tier_1", "Debian", "13", "10.10.2.22", cpus: 8, memoryGb: 32),
        Virtual("srv-idp-01", "Sign-in server.", "tier_1", Ubuntu, "24.04 LTS", "10.10.1.61", cpus: 4, memoryGb: 16),
        Virtual("srv-idp-02", "Second sign-in server.", "tier_1", Ubuntu, "24.04 LTS", "10.10.1.62", cpus: 4, memoryGb: 16),
        Virtual("srv-print-01", "Print server.", "tier_3", Windows, "2025", "10.10.1.71", cpus: 2, memoryGb: 8),
        Virtual("srv-phone-01", "Phone system server.", "tier_2", "Debian", "12", "10.10.1.81", cpus: 4, memoryGb: 8),
        Virtual("srv-dc-01", "Domain controller and internal DNS.", "tier_1", Windows, "2025", "10.10.1.91", cpus: 4, memoryGb: 16),
        Virtual("srv-dc-02", "Second domain controller and internal DNS.", "tier_1", Windows, "2025", "10.10.1.92", cpus: 4, memoryGb: 16),
        Virtual("srv-mon-01", "Monitoring server.", "tier_3", Ubuntu, "24.04 LTS", "10.10.1.51", cpus: 4, memoryGb: 16),
        Virtual("srv-test-01", "Test systems of payroll, HR and the customer portal.", "tier_4", Ubuntu, "24.04 LTS", "10.10.3.11", cpus: 8, memoryGb: 48, environment: "test"),
        Physical("srv-db-01", "Database server for payroll and sign-in.", "tier_1", Ubuntu, "24.04 LTS", "10.10.1.21", London, cpus: 16, memoryGb: 128, boughtDays: -660),
        Physical("srv-db-02", "Database server for everything else.", "tier_1", Ubuntu, "24.04 LTS", "10.10.1.22", London, cpus: 16, memoryGb: 256, boughtDays: -660),
        Physical("srv-file-01", "File server for team shares.", "tier_2", Windows, "2025", "10.10.1.31", London, cpus: 8, memoryGb: 64, boughtDays: -540),
        Physical("srv-file-02", "File server of the Leeds office.", "tier_3", Windows, "2022", "10.30.1.31", Leeds, cpus: 8, memoryGb: 32, boughtDays: -1010),
        Physical("srv-backup-01", "Backup server.", "tier_2", Ubuntu, "24.04 LTS", "10.10.1.41", London, cpus: 8, memoryGb: 64, boughtDays: -540),
        new("srv-dr-01", "server", "srv-dr-01", "Recovery server; starts payroll and sign-in if London is lost.", "server-team", CiStatus.Active,
            d => ServerFields(Common(d, "disaster_recovery", "tier_2", null, Recovery), "srv-dr-01", Ubuntu, "24.04 LTS", "10.40.1.11", cpus: 8, memoryGb: 64, isVirtual: true).With("in_service_on", Date(d, -600))),
        new("srv-old-web", "server", "srv-old-web", "Old web server, replaced by srv-web-01 and srv-web-02.", "server-team", CiStatus.Retired,
            d => ServerFields(Common(d, "production", "tier_4", null, London, stage: "disposed"), "srv-old-web", "Debian", "10", ip: null, cpus: 2, memoryGb: 4, isVirtual: true).With("in_service_on", Date(d, -2400)).With("retired_on", Date(d, -52))),
        new("srv-db-03", "server", "srv-db-03", "Replacement for srv-db-01, ordered.", "server-team", CiStatus.Inactive,
            d => Common(d, "production", "tier_1", null, London, stage: "on_order").With("manufacturer", "Dell").With("model", "PowerEdge R770").With("cpu_count", 32).With("memory_gb", 512).With("is_virtual", false)),
        Host("hv-01", "Runs virtual servers in the London DC.", London, "10.10.1.5", "london-01", "production", "tier_1", memoryGb: 1024, boughtDays: -480),
        Host("hv-02", "Runs virtual servers in the London DC.", London, "10.10.1.6", "london-01", "production", "tier_1", memoryGb: 1024, boughtDays: -480),
        Host("hv-dr-01", "Runs the recovery servers.", Recovery, "10.40.1.5", "manchester-01", "disaster_recovery", "tier_2", memoryGb: 512, boughtDays: -620),

        Network("fw-edge-01", "Edge firewall, active.", "firewall", "Fortinet", "FortiGate 200F", "7.4.5", "10.10.0.1", London),
        Network("fw-edge-02", "Edge firewall, standby.", "firewall", "Fortinet", "FortiGate 200F", "7.4.5", "10.10.0.4", London),
        Network("sw-core-01", "Core switch, London DC.", "switch", "Cisco", "Catalyst 9300", "17.12", "10.10.0.2", London),
        Network("sw-core-02", "Second core switch, London DC.", "switch", "Cisco", "Catalyst 9300", "17.12", "10.10.0.5", London),
        Network("vpn-gw-01", "VPN gateway.", "router", "Fortinet", "FortiGate 100F", "7.4.5", "10.10.0.3", London),
        Network("rt-wan-01", "Internet router, London.", "router", "Cisco", "ISR 4451", "17.9", "10.10.0.6", London),
        Network("lb-web-01", "Load balancer for the website and the customer portal.", "load_balancer", "F5", "BIG-IP r2600", "17.1", "10.10.2.5", London),
        Network("sw-office-01", "Office switch, second floor.", "switch", "Cisco", "Catalyst 9200", "17.12", "10.20.0.2", Office, "tier_2"),
        Network("sw-office-02", "Office switch, third floor.", "switch", "Cisco", "Catalyst 9200", "17.12", "10.20.0.3", Office, "tier_2"),
        Network("sw-office-03", "Office switch, ground floor.", "switch", "Cisco", "Catalyst 9200", "17.12", "10.20.0.4", Office, "tier_2"),
        Network("ap-office-01", "Wireless access point, reception.", "wireless_access_point", "Aruba", "AP-635", "10.6", "10.20.0.11", Office, "tier_3"),
        Network("ap-office-02", "Wireless access point, second floor.", "wireless_access_point", "Aruba", "AP-635", "10.6", "10.20.0.12", Office, "tier_3"),
        Network("ap-office-03", "Wireless access point, meeting rooms.", "wireless_access_point", "Aruba", "AP-635", "10.6", "10.20.0.13", Office, "tier_3"),
        Network("ap-office-04", "Wireless access point, third floor.", "wireless_access_point", "Aruba", "AP-635", "10.6", "10.20.0.14", Office, "tier_3"),
        Network("rt-wan-02", "Internet router, Leeds, with a mobile backup.", "router", "Cisco", "ISR 4331", "17.9", "10.30.0.6", Leeds, "tier_2"),
        Network("fw-leeds-01", "Firewall of the Leeds office.", "firewall", "Fortinet", "FortiGate 60F", "7.4.5", "10.30.0.1", Leeds, "tier_2"),
        Network("sw-leeds-01", "Switch of the Leeds office.", "switch", "Cisco", "Catalyst 9200", "17.12", "10.30.0.2", Leeds, "tier_2"),
        Network("ap-leeds-01", "Wireless access point, Leeds meeting room.", "wireless_access_point", "Aruba", "AP-735", "10.7", "10.30.0.11", Leeds, "tier_3", boughtDays: -30, inServiceDays: -5),
        Network("ap-leeds-02", "Wireless access point, Leeds open office.", "wireless_access_point", "Aruba", "AP-735", "10.7", "10.30.0.12", Leeds, "tier_3", boughtDays: -30, inServiceDays: -5),
        new("vpn-gw-02", "network_device", "vpn-gw-02", "Second VPN gateway, waiting to be installed.", "network", CiStatus.Inactive,
            d => Hardware(Common(d, "production", "tier_1", null, "Stores", stage: "in_stock"), d, "vpn-gw-02", "Fortinet", "FortiGate 100F", ip: null, boughtDays: -12).With("network_role", "router").With("firmware_version", "7.6.1")),
        new("ap-old-leeds", "network_device", "ap-old-leeds", "Old wireless access point from Leeds, replaced.", "network", CiStatus.Retired,
            d => Hardware(Common(d, "production", "tier_4", null, "Stores", stage: "awaiting_disposal"), d, "ap-old-leeds", "Aruba", "AP-305", ip: null, boughtDays: -2800)
                .With("network_role", "wireless_access_point").With("in_service_on", Date(d, -2780)).With("retired_on", Date(d, -5))),

        CloudItem("cloud-cdn", "website-cdn", "Content delivery for the public website.", "applications", "mei", "tier_2", "Global", "Microsoft.Cdn/profiles"),
        CloudItem("cloud-backup", "backupcopy", "Encrypted second copy of the backups.", "server-team", "manager", "tier_2", Cloud, "Microsoft.Storage/storageAccounts", inServiceDays: -11),
        CloudItem("cloud-portal-files", "portalfiles", "Invoices and delivery notes customers download.", "applications", "hannah", "tier_1", Cloud, "Microsoft.Storage/storageAccounts"),
        CloudItem("cloud-keyvault", "noetrum-keys", "Keys and secrets of applications.", "applications", "manager", "tier_1", Cloud, "Microsoft.KeyVault/vaults"),
        CloudItem("cloud-dns", "noetrum.test", "Public DNS zone.", "network", "manager", "tier_1", "Global", "Microsoft.Network/dnsZones"),

        Certificate("cert-website", "www.noetrum.test", "TLS certificate of the public website.", "tier_1", renewedDays: -7),
        Certificate("cert-payroll", "payroll.noetrum.test", "TLS certificate of payroll.", "tier_2", renewedDays: -60),
        Certificate("cert-sso", "sso.noetrum.test", "TLS certificate of the sign-in service.", "tier_1", renewedDays: -39),
        Certificate("cert-portal", "portal.noetrum.test", "TLS certificate of the customer portal.", "tier_1", renewedDays: -13),
        Certificate("cert-vpn", "vpn.noetrum.test", "TLS certificate of the VPN gateway. Renewal is planned.", "tier_1", renewedDays: -335),
        Certificate("cert-intranet", "intranet.noetrum.test", "TLS certificate of the intranet.", "tier_3", renewedDays: -210),

        .. Laptops(),
        new("dt-0201", "computer", "dt-0201", "Reception desktop.", "service-desk", CiStatus.Active,
            d => DeviceFields(Common(d, null, "tier_4", null, Office), d, "dt-0201", "Dell", "OptiPlex 7020", "Windows 11", "24H2", usedBy: null, boughtDays: -420)),
        new("dt-0202", "computer", "dt-0202", "Computer in the Aurora meeting room.", "service-desk", CiStatus.Active,
            d => DeviceFields(Common(d, null, "tier_4", null, Office), d, "dt-0202", "Dell", "OptiPlex 7020", "Windows 11", "24H2", usedBy: null, boughtDays: -420)),
        new("lt-0201", "computer", "lt-0201", "Spare laptop, ready to hand out.", "service-desk", CiStatus.Inactive,
            d => DeviceFields(Common(d, null, "tier_4", null, "Stores", stage: "in_stock"), d, "lt-0201", "Lenovo", "ThinkPad T14", "Windows 11", "24H2", usedBy: null, boughtDays: -60, inService: false)),
        new("lt-0202", "computer", "lt-0202", "Spare laptop, ready to hand out.", "service-desk", CiStatus.Inactive,
            d => DeviceFields(Common(d, null, "tier_4", null, "Stores", stage: "in_stock"), d, "lt-0202", "Lenovo", "ThinkPad X1 Carbon", "Windows 11", "24H2", usedBy: null, boughtDays: -60, inService: false)),
        new("lt-0203", "computer", "lt-0203", "Back from the supplier for a new mainboard.", "service-desk", CiStatus.Inactive,
            d => DeviceFields(Common(d, null, "tier_4", null, "With the supplier", stage: "in_maintenance"), d, "lt-0203", "Dell", "Latitude 7450", "Windows 11", "24H2", usedBy: null, boughtDays: -500)),
        new("lt-0001", "computer", "lt-0001", "Old laptop, decommissioned.", "service-desk", CiStatus.Retired,
            d => DeviceFields(Common(d, null, "tier_4", null, "Stores", stage: "awaiting_disposal"), d, "lt-0001", "Lenovo", "ThinkPad T480", "Windows 10", "22H2", usedBy: null, boughtDays: -2830).With("retired_on", Date(d, -180))),
        new("lt-0002", "computer", "lt-0002", "Old laptop, wiped and recycled.", "service-desk", CiStatus.Retired,
            d => DeviceFields(Common(d, null, "tier_4", null, null, stage: "disposed"), d, "lt-0002", "Lenovo", "ThinkPad T480", "Windows 10", "22H2", usedBy: null, boughtDays: -2900).With("retired_on", Date(d, -240))),
        .. Phones(),
    ];

    private static readonly (string Source, RelationshipKind Kind, string[] Targets)[] Relationships =
    [
        ("svc-email", RelationshipKind.DependsOn, ["app-mail", "svc-identity"]),
        ("svc-payroll", RelationshipKind.DependsOn, ["app-payroll", "svc-identity"]),
        ("svc-website", RelationshipKind.DependsOn, ["app-cms", "lb-web-01", "cloud-cdn", "cloud-dns"]),
        ("svc-vpn", RelationshipKind.DependsOn, ["vpn-gw-01", "svc-identity"]),
        ("svc-files", RelationshipKind.DependsOn, ["srv-file-01", "srv-file-02"]),
        ("svc-crm", RelationshipKind.DependsOn, ["app-crm", "svc-identity"]),
        ("svc-wifi", RelationshipKind.DependsOn, ["ap-office-01", "ap-office-02", "ap-office-03", "ap-office-04", "ap-leeds-01", "ap-leeds-02"]),
        ("svc-identity", RelationshipKind.DependsOn, ["app-idp", "srv-dc-01", "srv-dc-02"]),
        ("svc-portal", RelationshipKind.DependsOn, ["app-portal", "lb-web-01", "cloud-dns"]),
        ("svc-hr", RelationshipKind.DependsOn, ["app-hr", "svc-identity"]),
        ("svc-finance", RelationshipKind.DependsOn, ["app-finance", "svc-identity"]),
        ("svc-intranet", RelationshipKind.DependsOn, ["app-intranet", "svc-identity"]),
        ("svc-print", RelationshipKind.DependsOn, ["app-print"]),
        ("svc-phone", RelationshipKind.DependsOn, ["app-phone"]),
        ("svc-backup", RelationshipKind.DependsOn, ["app-backup", "cloud-backup"]),
        ("svc-monitoring", RelationshipKind.DependsOn, ["app-monitoring"]),

        ("app-payroll", RelationshipKind.DependsOn, ["db-payroll"]),
        ("app-cms", RelationshipKind.DependsOn, ["db-cms"]),
        ("app-idp", RelationshipKind.DependsOn, ["db-idp"]),
        ("app-portal", RelationshipKind.DependsOn, ["db-portal", "cloud-portal-files", "app-crm"]),
        ("app-hr", RelationshipKind.DependsOn, ["db-hr"]),
        ("app-finance", RelationshipKind.DependsOn, ["db-finance"]),
        ("app-intranet", RelationshipKind.DependsOn, ["db-intranet"]),
        ("app-payroll-test", RelationshipKind.DependsOn, ["db-payroll-test"]),
        ("app-portal-test", RelationshipKind.DependsOn, ["db-portal-test"]),

        ("app-payroll", RelationshipKind.RunsOn, ["srv-app-01"]),
        ("app-cms", RelationshipKind.RunsOn, ["srv-web-01", "srv-web-02"]),
        ("app-idp", RelationshipKind.RunsOn, ["srv-idp-01", "srv-idp-02"]),
        ("app-portal", RelationshipKind.RunsOn, ["srv-portal-01", "srv-portal-02"]),
        ("app-hr", RelationshipKind.RunsOn, ["srv-app-02"]),
        ("app-finance", RelationshipKind.RunsOn, ["srv-app-02"]),
        ("app-intranet", RelationshipKind.RunsOn, ["srv-app-03"]),
        ("app-print", RelationshipKind.RunsOn, ["srv-print-01"]),
        ("app-phone", RelationshipKind.RunsOn, ["srv-phone-01"]),
        ("app-backup", RelationshipKind.RunsOn, ["srv-backup-01"]),
        ("app-monitoring", RelationshipKind.RunsOn, ["srv-mon-01"]),
        ("app-payroll-test", RelationshipKind.RunsOn, ["srv-test-01"]),
        ("app-portal-test", RelationshipKind.RunsOn, ["srv-test-01"]),
        ("app-hr-test", RelationshipKind.RunsOn, ["srv-test-01"]),
        ("db-payroll", RelationshipKind.RunsOn, ["srv-db-01"]),
        ("db-idp", RelationshipKind.RunsOn, ["srv-db-01"]),
        ("db-cms", RelationshipKind.RunsOn, ["srv-db-02"]),
        ("db-portal", RelationshipKind.RunsOn, ["srv-db-02"]),
        ("db-hr", RelationshipKind.RunsOn, ["srv-db-02"]),
        ("db-finance", RelationshipKind.RunsOn, ["srv-db-02"]),
        ("db-intranet", RelationshipKind.RunsOn, ["srv-db-02"]),
        ("db-payroll-test", RelationshipKind.RunsOn, ["srv-test-01"]),
        ("db-portal-test", RelationshipKind.RunsOn, ["srv-test-01"]),

        ("srv-app-01", RelationshipKind.HostedOn, ["hv-01"]),
        ("srv-app-02", RelationshipKind.HostedOn, ["hv-02"]),
        ("srv-app-03", RelationshipKind.HostedOn, ["hv-02"]),
        ("srv-web-01", RelationshipKind.HostedOn, ["hv-01"]),
        ("srv-web-02", RelationshipKind.HostedOn, ["hv-02"]),
        ("srv-portal-01", RelationshipKind.HostedOn, ["hv-01"]),
        ("srv-portal-02", RelationshipKind.HostedOn, ["hv-02"]),
        ("srv-idp-01", RelationshipKind.HostedOn, ["hv-01"]),
        ("srv-idp-02", RelationshipKind.HostedOn, ["hv-02"]),
        ("srv-print-01", RelationshipKind.HostedOn, ["hv-02"]),
        ("srv-phone-01", RelationshipKind.HostedOn, ["hv-01"]),
        ("srv-dc-01", RelationshipKind.HostedOn, ["hv-01"]),
        ("srv-dc-02", RelationshipKind.HostedOn, ["hv-02"]),
        ("srv-mon-01", RelationshipKind.HostedOn, ["hv-01"]),
        ("srv-test-01", RelationshipKind.HostedOn, ["hv-02"]),
        ("srv-dr-01", RelationshipKind.HostedOn, ["hv-dr-01"]),

        ("hv-01", RelationshipKind.ConnectedTo, ["sw-core-01", "sw-core-02"]),
        ("hv-02", RelationshipKind.ConnectedTo, ["sw-core-01", "sw-core-02"]),
        ("srv-db-01", RelationshipKind.ConnectedTo, ["sw-core-01", "sw-core-02"]),
        ("srv-db-02", RelationshipKind.ConnectedTo, ["sw-core-01", "sw-core-02"]),
        ("srv-file-01", RelationshipKind.ConnectedTo, ["sw-core-01"]),
        ("srv-backup-01", RelationshipKind.ConnectedTo, ["sw-core-02"]),
        ("srv-file-02", RelationshipKind.ConnectedTo, ["sw-leeds-01"]),
        ("hv-dr-01", RelationshipKind.ConnectedTo, ["rt-wan-01"]),
        ("sw-core-01", RelationshipKind.ConnectedTo, ["fw-edge-01", "sw-core-02"]),
        ("sw-core-02", RelationshipKind.ConnectedTo, ["fw-edge-02"]),
        ("fw-edge-01", RelationshipKind.ConnectedTo, ["rt-wan-01"]),
        ("fw-edge-02", RelationshipKind.ConnectedTo, ["rt-wan-01"]),
        ("vpn-gw-01", RelationshipKind.ConnectedTo, ["fw-edge-01"]),
        ("lb-web-01", RelationshipKind.ConnectedTo, ["fw-edge-01"]),
        ("sw-office-01", RelationshipKind.ConnectedTo, ["sw-core-01"]),
        ("sw-office-02", RelationshipKind.ConnectedTo, ["sw-core-01"]),
        ("sw-office-03", RelationshipKind.ConnectedTo, ["sw-core-02"]),
        ("ap-office-01", RelationshipKind.ConnectedTo, ["sw-office-03"]),
        ("ap-office-02", RelationshipKind.ConnectedTo, ["sw-office-01"]),
        ("ap-office-03", RelationshipKind.ConnectedTo, ["sw-office-01"]),
        ("ap-office-04", RelationshipKind.ConnectedTo, ["sw-office-02"]),
        ("fw-leeds-01", RelationshipKind.ConnectedTo, ["rt-wan-02"]),
        ("sw-leeds-01", RelationshipKind.ConnectedTo, ["fw-leeds-01"]),
        ("ap-leeds-01", RelationshipKind.ConnectedTo, ["sw-leeds-01"]),
        ("ap-leeds-02", RelationshipKind.ConnectedTo, ["sw-leeds-01"]),

        ("svc-website", RelationshipKind.Uses, ["cert-website"]),
        ("app-payroll", RelationshipKind.Uses, ["cert-payroll"]),
        ("app-idp", RelationshipKind.Uses, ["cert-sso"]),
        ("app-portal", RelationshipKind.Uses, ["cert-portal", "cloud-keyvault"]),
        ("app-intranet", RelationshipKind.Uses, ["cert-intranet"]),
        ("vpn-gw-01", RelationshipKind.Uses, ["cert-vpn"]),
        ("lt-0101", RelationshipKind.Uses, ["svc-vpn"]),
        ("lt-0102", RelationshipKind.Uses, ["svc-vpn", "svc-finance"]),
        ("lt-0103", RelationshipKind.Uses, ["svc-payroll", "svc-finance"]),
        ("lt-0105", RelationshipKind.Uses, ["svc-crm"]),
        ("lt-0106", RelationshipKind.Uses, ["svc-crm"]),
        ("lt-0107", RelationshipKind.Uses, ["svc-crm"]),
    ];

    public int Order => 20;

    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => db.Items.AnyAsync(cancellationToken);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        using var actor = AuditActorScope.Begin(AuditActor.Automation(SampleDataSet.ActorName));
        foreach (var sample in Items)
        {
            // Through the service, so types, lists and rules are checked as for anyone else.
            var created = await cmdb.CreateAsync(
                new CreateConfigurationItemRequest(sample.TypeKey, sample.Name, sample.Description, sample.Status, data.Get(SampleDataSet.Kinds.Group, sample.SupportGroup), sample.Ext(data)), cancellationToken);
            SampleDataSet.Check(sample.Key, created.Error?.Errors);
            data.Add(SampleDataSet.Kinds.ConfigurationItem, sample.Key, created.Value!.Item.Id);
        }

        // Tickets say "the requester's laptop" without knowing its name.
        foreach (var (person, name, _, _, _, _, _) in LaptopUsers)
        {
            data.Add(SampleDataSet.Kinds.ConfigurationItem, $"laptop:{person}", data.Get(SampleDataSet.Kinds.ConfigurationItem, name));
        }

        foreach (var (person, name, _, _) in PhoneUsers)
        {
            data.Add(SampleDataSet.Kinds.ConfigurationItem, $"phone:{person}", data.Get(SampleDataSet.Kinds.ConfigurationItem, name));
        }

        var now = timeProvider.GetUtcNow();
        foreach (var (source, kind, targets) in Relationships)
        {
            db.Relationships.AddRange(targets.Select(target => new CiRelationship(
                OrderedIds.Next(now), data.Get(SampleDataSet.Kinds.ConfigurationItem, source), kind, data.Get(SampleDataSet.Kinds.ConfigurationItem, target), now)));
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static readonly (string Person, string Name, string Whose, string Manufacturer, string Model, string Location, int BoughtDays)[] LaptopUsers =
    [
        ("user", "lt-0101", "Uma's", "Lenovo", "ThinkPad T14", Office, -640),
        ("priya", "lt-0102", "Priya's", "Apple", "MacBook Air 13", Office, -410),
        ("sofia", "lt-0103", "Sofia's", "Lenovo", "ThinkPad T14", Office, -1840),
        ("daniel", "lt-0104", "Daniel's", "Lenovo", "ThinkPad T14", Office, -930),
        ("hannah", "lt-0105", "Hannah's", "Apple", "MacBook Pro 14", Office, -520),
        ("james", "lt-0106", "James's", "Dell", "Latitude 7450", Office, -700),
        ("aisha", "lt-0107", "Aisha's", "Dell", "Latitude 7450", Office, -300),
        ("ingrid", "lt-0108", "Ingrid's", "Lenovo", "ThinkPad X1 Carbon", Leeds, -590),
        ("lucas", "lt-0109", "Lucas's", "Lenovo", "ThinkPad T14", Office, -1200),
        ("mei", "lt-0110", "Mei's", "Apple", "MacBook Pro 14", Office, -480),
        ("pedro", "lt-0111", "Pedro's", "Dell", "Precision 5690", Office, -70),
        ("ben", "lt-0112", "Ben's", "Lenovo", "ThinkPad T14", Office, -860),
        ("manager", "lt-0113", "Morgan's", "Lenovo", "ThinkPad X1 Carbon", Office, -350),
        ("lead", "lt-0114", "Lee's", "Lenovo", "ThinkPad X1 Carbon", Office, -350),
        ("agent", "lt-0115", "Alex's", "Lenovo", "ThinkPad T14", Office, -440),
        ("nina", "lt-0116", "Nina's", "Lenovo", "ThinkPad T14", Office, -440),
        ("omar", "lt-0117", "Omar's", "Lenovo", "ThinkPad T14", Office, -440),
        ("diego", "lt-0118", "Diego's", "Dell", "Latitude 7450", Office, -610),
        ("olivia", "lt-0119", "Olivia's", "Lenovo", "ThinkPad X1 Carbon", Office, -80),
        ("noah", "lt-0120", "Noah's", "Dell", "Latitude 7450", Office, -1010),
        ("fatima", "lt-0121", "Fatima's", "Dell", "Latitude 7440", Office, -1180),
        ("henrik", "lt-0122", "Henrik's", "Lenovo", "ThinkPad T14", Office, -42),
        ("lucia", "lt-0123", "Lucia's", "Lenovo", "ThinkPad T14", Office, -770),
        ("kwame", "lt-0124", "Kwame's", "Apple", "MacBook Air 13", Office, -390),
        ("emma", "lt-0125", "Emma's", "Dell", "Latitude 7450", Office, -560),
        ("anika", "lt-0126", "Anika's", "Lenovo", "ThinkPad X1 Carbon", Office, -40),
        ("zoe", "lt-0127", "Zoe's", "Lenovo", "ThinkPad T14", Leeds, -720),
        ("samuel", "lt-0128", "Samuel's", "Dell", "Precision 5480", Leeds, -950),
        ("mila", "lt-0129", "Mila's", "Lenovo", "ThinkPad T14", Leeds, -690),
        ("marek", "lt-0130", "Marek's", "Lenovo", "ThinkPad P14s", Office, -500),
        ("yuki", "lt-0131", "Yuki's", "Lenovo", "ThinkPad P14s", Office, -260),
        ("raj", "lt-0132", "Raj's", "Lenovo", "ThinkPad P14s", Office, -500),
        ("viktor", "lt-0133", "Viktor's", "Lenovo", "ThinkPad P14s", Office, -270),
        ("chloe", "lt-0134", "Chloe's", "Apple", "MacBook Pro 14", Office, -330),
        ("elena", "lt-0135", "Elena's", "Lenovo", "ThinkPad T14", Office, -280),
        ("grace", "lt-0136", "Grace's", "Lenovo", "ThinkPad T14", Office, -450),
        ("ella", "lt-0137", "Ella's", "Lenovo", "ThinkPad T14", Office, -210),
        ("tom", "lt-0138", "Tom's", "Lenovo", "ThinkPad X1 Carbon", Leeds, -430),
        ("knowledge", "lt-0139", "Kim's", "Lenovo", "ThinkPad T14", Office, -650),
        ("cmdb", "lt-0140", "Cody's", "Lenovo", "ThinkPad T14", Office, -650),
        ("cab", "lt-0141", "Casey Cab's", "Dell", "Latitude 7450", Office, -540),
        ("config", "lt-0142", "Casey Config's", "Lenovo", "ThinkPad T14", Office, -540),
        ("admin", "lt-0143", "Ada's", "Lenovo", "ThinkPad P14s", Office, -370),
    ];

    private static readonly (string Person, string Name, string Whose, string Model)[] PhoneUsers =
    [
        ("hannah", "mob-0301", "Hannah's", "iPhone 16"),
        ("manager", "mob-0302", "Morgan's", "iPhone 16"),
        ("tom", "mob-0303", "Tom's", "Galaxy S25"),
        ("priya", "mob-0304", "Priya's", "iPhone 16"),
        ("james", "mob-0305", "James's", "Galaxy S25"),
        ("olivia", "mob-0306", "Olivia's", "iPhone 16"),
        ("emma", "mob-0307", "Emma's", "Galaxy S25"),
        ("henrik", "mob-0308", "Henrik's", "iPhone 16"),
        ("kwame", "mob-0309", "Kwame's", "Galaxy S25"),
        ("lead", "mob-0310", "Lee's", "Galaxy S25"),
        ("marek", "mob-0311", "Marek's", "Galaxy S25"),
        ("zoe", "mob-0312", "Zoe's", "iPhone 16"),
    ];

    private static IEnumerable<SampleItem> Laptops() => LaptopUsers.Select(u => new SampleItem(u.Name, "computer", u.Name, $"{u.Whose} laptop.", "service-desk", CiStatus.Active, d =>
    {
        var isMac = u.Manufacturer == "Apple";
        return DeviceFields(Common(d, null, "tier_4", null, u.Location), d, u.Name, u.Manufacturer, u.Model, isMac ? "macOS" : "Windows 11", isMac ? "26.1" : "24H2", u.Person, u.BoughtDays);
    }));

    private static IEnumerable<SampleItem> Phones() => PhoneUsers.Select((u, index) => new SampleItem(u.Name, "mobile_device", u.Name, $"{u.Whose} phone.", "service-desk", CiStatus.Active, d =>
    {
        var isApple = u.Model.StartsWith("iPhone", StringComparison.Ordinal);
        return DeviceFields(Common(d, null, "tier_4", null, u.Person is "tom" or "zoe" ? Leeds : Office), d, u.Name, isApple ? "Apple" : "Samsung", u.Model, isApple ? "iOS" : "Android", isApple ? "26.1" : "16", u.Person, -50 - (index * 30))
            .With("disk_gb", 128).With("phone_number", $"+44 20 7946 03{index + 1:D2}");
    }));

    private static SampleItem Service(string key, string name, string description, string group, string owner, string hours, bool customerFacing = false) =>
        new(key, "business_service", name, description, group, CiStatus.Active,
            d => Common(d, "production", customerFacing ? "tier_1" : "tier_2", owner, location: null)
                .With("customer_facing", customerFacing).With("service_hours", hours)
                .With("rto_minutes", customerFacing ? 60 : 240).With("rpo_minutes", customerFacing ? 15 : 60));

    private static SampleItem App(
        string key, string name, string description, string criticality, string owner, string location, string vendor, string version, string? url, string classification,
        int? rto = null, int? rpo = null, string environment = "production") =>
        new(key, "application", name, description, "applications", CiStatus.Active, d =>
        {
            var ext = Common(d, environment, criticality, owner, location).With("vendor", vendor).With("version", version).With("data_classification", classification);
            foreach (var (field, value) in new (string, JsonNode?)[] { ("url", url), ("rto_minutes", rto), ("rpo_minutes", rpo) })
            {
                if (value is not null)
                {
                    ext[field] = value;
                }
            }

            return ext;
        });

    private static SampleItem Database(string key, string name, string description, string criticality, string owner, string location, string version, string classification, string environment = "production") =>
        new(key, "database", name, description, "server-team", CiStatus.Active,
            d => Common(d, environment, criticality, owner, location).With("vendor", "PostgreSQL Global Development Group").With("version", version)
                .With("database_engine", $"PostgreSQL {version.Split('.')[0]}").With("data_classification", classification));

    /// <summary>A virtual server: nobody bought it, so it has no asset tag, serial number or warranty.</summary>
    private static SampleItem Virtual(
        string name, string description, string criticality, string os, string osVersion, string ip, int cpus, int memoryGb, string environment = "production", int inServiceDays = -470) =>
        new(name, "server", name, description, "server-team", CiStatus.Active,
            d => ServerFields(Common(d, environment, criticality, null, London), name, os, osVersion, ip, cpus, memoryGb, isVirtual: true).With("in_service_on", Date(d, inServiceDays)));

    private static SampleItem Physical(string name, string description, string criticality, string os, string osVersion, string ip, string location, int cpus, int memoryGb, int boughtDays) =>
        new(name, "server", name, description, "server-team", CiStatus.Active,
            d => ServerFields(Hardware(Common(d, "production", criticality, null, location), d, name, "Dell", "PowerEdge R760", ip, boughtDays, warrantyYears: 5), name, os, osVersion, ip, cpus, memoryGb, isVirtual: false)
                .With("in_service_on", Date(d, boughtDays + 30)));

    private static SampleItem Host(string name, string description, string location, string ip, string cluster, string environment, string criticality, int memoryGb, int boughtDays) =>
        new(name, "hypervisor_host", name, description, "server-team", CiStatus.Active,
            d => Hardware(Common(d, environment, criticality, null, location), d, name, "Dell", "PowerEdge R760", ip, boughtDays, warrantyYears: 5)
                .With("cpu_count", 64).With("memory_gb", memoryGb).With("disk_gb", 15360).With("is_virtual", false)
                .With("hypervisor", "VMware ESXi 8").With("cluster_name", cluster).With("in_service_on", Date(d, boughtDays + 30)).With("support_ends_on", "2027-10-11"));

    private static SampleItem Network(
        string name, string description, string role, string manufacturer, string model, string firmware, string ip, string location, string criticality = "tier_1", int boughtDays = -730, int? inServiceDays = null) =>
        new(name, "network_device", name, description, "network", CiStatus.Active,
            d => Hardware(Common(d, "production", criticality, null, location), d, name, manufacturer, model, ip, boughtDays, warrantyYears: 5)
                .With("network_role", role).With("firmware_version", firmware).With("in_service_on", Date(d, inServiceDays ?? (boughtDays + 20))));

    private static SampleItem CloudItem(string key, string name, string description, string group, string owner, string criticality, string location, string resourceType, int inServiceDays = -400) =>
        new(key, "cloud_resource", name, description, group, CiStatus.Active,
            d => Common(d, "production", criticality, owner, location)
                .With("cloud_provider", "azure").With("cloud_account", "Noetrum Production").With("resource_type", resourceType).With("in_service_on", Date(d, inServiceDays)));

    /// <summary>A certificate valid for a year from when it was last renewed.</summary>
    private static SampleItem Certificate(string key, string name, string description, string criticality, int renewedDays) =>
        new(key, "certificate", name, description, "applications", CiStatus.Active,
            d => Common(d, "production", criticality, "manager", location: null)
                .With("subject", $"CN={name}").With("issuer", "Example CA").With("in_service_on", Date(d, renewedDays)).With("expires_on", Date(d, renewedDays + 365)));

    private static JsonObject Common(SampleDataSet data, string? environment, string criticality, string? owner, string? location, string stage = "in_use")
    {
        var ext = new JsonObject { ["criticality"] = criticality, ["lifecycle_stage"] = stage };
        if (environment is not null)
        {
            ext["environment"] = environment;
        }

        if (owner is not null)
        {
            ext["business_owner"] = data.Get(SampleDataSet.Kinds.Person, owner).ToString();
        }

        if (location is not null)
        {
            ext["location"] = location;
        }

        return ext;
    }

    private static JsonObject ServerFields(JsonObject ext, string name, string os, string osVersion, string? ip, int cpus, int memoryGb, bool isVirtual)
    {
        ext["host_name"] = $"{name}.noetrum.test";
        if (ip is not null)
        {
            ext["ip_address"] = ip;
            ext["mac_address"] = Mac(ip);
        }

        return ext.With("operating_system", os).With("os_version", osVersion).With("cpu_count", cpus).With("memory_gb", memoryGb).With("is_virtual", isVirtual);
    }

    private static JsonObject DeviceFields(
        JsonObject ext, SampleDataSet data, string name, string manufacturer, string model, string os, string osVersion, string? usedBy, int boughtDays, bool inService = true)
    {
        Hardware(ext, data, name, manufacturer, model, ip: null, boughtDays).With("operating_system", os).With("os_version", osVersion);
        if (inService)
        {
            ext["in_service_on"] = Date(data, boughtDays + 14);
        }

        if (usedBy is not null)
        {
            ext["used_by"] = data.Get(SampleDataSet.Kinds.Person, usedBy).ToString();
        }

        return ext;
    }

    /// <summary>What comes with equipment someone bought.</summary>
    private static JsonObject Hardware(JsonObject ext, SampleDataSet data, string name, string manufacturer, string model, string? ip, int boughtDays, int warrantyYears = 3)
    {
        // Stable, readable fake identifiers derived from the name.
        var suffix = name.Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        ext["asset_tag"] = $"AT-{suffix}";
        ext["serial_number"] = $"SN-{suffix}-{data.Now.AddDays(boughtDays).Year}";
        ext["manufacturer"] = manufacturer;
        ext["model"] = model;
        ext["host_name"] = $"{name}.noetrum.test";
        if (ip is not null)
        {
            ext["ip_address"] = ip;
            ext["mac_address"] = Mac(ip);
        }

        return ext.With("purchased_on", Date(data, boughtDays)).With("warranty_expires_on", data.Now.AddDays(boughtDays).AddYears(warrantyYears).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    /// <summary>A date relative to the load, so warranties and certificates stay believable whenever that is.</summary>
    private static string Date(SampleDataSet data, int days) => data.Now.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A fake address, unique because it's made from the IP address.</summary>
    private static string Mac(string ip) => "00:1a:" + string.Join(':', ip.Split('.').Select(part => byte.Parse(part, CultureInfo.InvariantCulture).ToString("x2", CultureInfo.InvariantCulture)));
}

internal static class SampleJson
{
    public static JsonObject With(this JsonObject ext, string key, JsonNode? value)
    {
        ext[key] = value;
        return ext;
    }
}

/// <summary>Links sample tickets to the configuration items they're about, once both exist.</summary>
internal sealed class CmdbSampleLinks(CmdbDbContext db) : ISampleDataLoader
{
    public int Order => 40;

    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        var by = data.Get(SampleDataSet.Kinds.Person, "agent");
        db.WorkItemLinks.AddRange(data.Affected.Select(a => new WorkItemLink(
            OrderedIds.Next(a.At), data.Get(SampleDataSet.Kinds.WorkItem, a.WorkItem), data.Get(SampleDataSet.Kinds.ConfigurationItem, a.ConfigurationItem), by, a.At)));
        await db.SaveChangesAsync(cancellationToken);
    }
}
