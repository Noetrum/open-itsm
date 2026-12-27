using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Cmdb.Data;

/// <summary>
/// A small service-based CMDB: seven business services with the applications, databases, servers and network gear
/// behind them, a few end-user devices, and one each of a phone, a hypervisor host, a cloud resource and a certificate. Extension values use the built-in configuration item fields.
/// </summary>
internal sealed class CmdbSampleData(CmdbDbContext db, TimeProvider timeProvider) : ISampleDataLoader
{
    internal sealed record SampleItem(string Key, string TypeKey, string CoreTypeKey, string Name, string Description, string? SupportGroup, CiStatus Status, Func<SampleDataSet, JsonObject> Ext);

    private static readonly SampleItem[] Items =
    [
        Service("svc-email", "Email", "Company email and calendars.", "applications", customerFacing: false, "24x7"),
        Service("svc-payroll", "Payroll", "Monthly payroll and payslips.", "applications", customerFacing: false, "Weekdays 08:00-18:00"),
        Service("svc-vpn", "Remote access (VPN)", "Lets staff reach internal systems from home.", "network", customerFacing: false, "24x7"),
        Service("svc-website", "Public website", "www.noetrum.test, the company's public site.", "applications", customerFacing: true, "24x7"),
        Service("svc-files", "File storage", "Team and personal file shares.", "server-team", customerFacing: false, "24x7"),
        Service("svc-crm", "Customer relationship management", "Customer records, quotes and orders.", "applications", customerFacing: false, "Weekdays 08:00-18:00"),
        Service("svc-wifi", "Office Wi-Fi", "Staff and guest wireless networks.", "network", customerFacing: false, "24x7"),

        new("app-mail", "application", "application", "Mail server", "Hosted mail platform.", "applications", CiStatus.Active,
            d => Common(d, "production", "tier_2", owner: "manager", "Cloud (EU West)").With("vendor", "Contoso").With("version", "2026.1")),
        new("app-payroll", "application", "application", "Payroll application", "Runs payroll calculations and payslips.", "applications", CiStatus.Active,
            d => Common(d, "production", "tier_1", owner: "manager", "London DC").With("vendor", "Fabrikam").With("version", "12.4").With("url", "https://payroll.noetrum.test")
                .With("data_classification", "restricted").With("rto_minutes", 240).With("rpo_minutes", 15)),
        new("app-cms", "application", "application", "Website CMS", "Content management for the public website.", "applications", CiStatus.Active,
            d => Common(d, "production", "tier_2", owner: "manager", "Cloud (EU West)").With("vendor", "Open source").With("version", "6.2").With("url", "https://www.noetrum.test")),
        new("db-payroll", "database", "database", "payroll-db", "Payroll database.", "server-team", CiStatus.Active,
            d => Common(d, "production", "tier_1", owner: "manager", "London DC").With("vendor", "PostgreSQL Global Development Group").With("version", "17.2").With("database_engine", "PostgreSQL 17")),

        new("app-crm", "application", "application", "CRM", "Hosted customer records.", "applications", CiStatus.Active,
            d => Common(d, "production", "tier_2", owner: "hannah", "Cloud (EU West)").With("vendor", "Northwind").With("version", "2026.3").With("url", "https://crm.noetrum.test").With("data_classification", "confidential")),
        new("app-payroll-test", "application", "application", "Payroll application (test)", "Where payroll releases are tried first.", "applications", CiStatus.Active,
            d => Common(d, "test", "tier_4", owner: "manager", "London DC").With("vendor", "Fabrikam").With("version", "12.5").With("url", "https://payroll-test.noetrum.test")),
        new("db-cms", "database", "database", "cms-db", "Website content database.", "server-team", CiStatus.Active,
            d => Common(d, "production", "tier_2", owner: "manager", "Cloud (EU West)").With("vendor", "PostgreSQL Global Development Group").With("version", "16.6").With("database_engine", "PostgreSQL 16")),

        Server("srv-app-01", "Application server for payroll.", "tier_1", "Ubuntu Server", "24.04 LTS", "10.10.1.11", "00:1a:2b:3c:4d:11", cpus: 8, memoryGb: 32, isVirtual: true),
        Server("srv-db-01", "Database server for payroll.", "tier_1", "Ubuntu Server", "24.04 LTS", "10.10.1.21", "00:1a:2b:3c:4d:21", cpus: 16, memoryGb: 128, isVirtual: false),
        Server("srv-web-01", "Web server for the public website.", "tier_2", "Debian", "13", "10.10.2.11", "00:1a:2b:3c:4d:31", cpus: 4, memoryGb: 16, isVirtual: true),

        Server("srv-web-02", "Second web server for the public website.", "tier_2", "Debian", "13", "10.10.2.12", "00:1a:2b:3c:4d:32", cpus: 4, memoryGb: 16, isVirtual: true),
        Server("srv-file-01", "File server for team shares.", "tier_2", "Windows Server", "2025", "10.10.1.31", "00:1a:2b:3c:4d:41", cpus: 8, memoryGb: 64, isVirtual: false),
        Server("srv-backup-01", "Backup server.", "tier_2", "Ubuntu Server", "24.04 LTS", "10.10.1.41", "00:1a:2b:3c:4d:51", cpus: 8, memoryGb: 64, isVirtual: false),
        Server("srv-mon-01", "Monitoring server.", "tier_3", "Ubuntu Server", "24.04 LTS", "10.10.1.51", "00:1a:2b:3c:4d:61", cpus: 4, memoryGb: 16, isVirtual: true),

        Network("fw-edge-01", "Edge firewall.", "firewall", "Fortinet", "FortiGate 200F", "7.4.5", "10.10.0.1", "00:1a:2b:3c:4d:01"),
        Network("sw-core-01", "Core switch, London DC.", "switch", "Cisco", "Catalyst 9300", "17.12", "10.10.0.2", "00:1a:2b:3c:4d:02"),
        Network("vpn-gw-01", "VPN gateway.", "router", "Fortinet", "FortiGate 100F", "7.4.5", "10.10.0.3", "00:1a:2b:3c:4d:03"),

        Network("sw-office-01", "Office switch, second floor.", "switch", "Cisco", "Catalyst 9200", "17.12", "10.20.0.2", "00:1a:2b:3c:4d:04"),
        Network("ap-office-01", "Wireless access point, reception.", "wireless_access_point", "Aruba", "AP-635", "10.6", "10.20.0.11", "00:1a:2b:3c:4d:05"),
        Network("ap-office-02", "Wireless access point, second floor.", "wireless_access_point", "Aruba", "AP-635", "10.6", "10.20.0.12", "00:1a:2b:3c:4d:06"),
        Network("lb-web-01", "Load balancer for the public website.", "load_balancer", "F5", "BIG-IP r2600", "17.1", "10.10.2.5", "00:1a:2b:3c:4d:07"),

        Device("lt-0101", "Uma's laptop.", "Lenovo", "ThinkPad T14", "Windows 11", "24H2", usedBy: "user"),
        Device("lt-0102", "Priya's laptop.", "Apple", "MacBook Air 13", "macOS", "15.2", usedBy: "priya"),
        Device("dt-0201", "Reception desktop.", "Dell", "OptiPlex 7020", "Windows 11", "24H2", usedBy: "tom"),
        Device("lt-0103", "Sofia's laptop.", "Lenovo", "ThinkPad T14", "Windows 11", "24H2", usedBy: "sofia"),
        Device("lt-0104", "Daniel's laptop.", "Lenovo", "ThinkPad T14", "Windows 11", "24H2", usedBy: "daniel"),
        Device("lt-0105", "Hannah's laptop.", "Apple", "MacBook Pro 14", "macOS", "15.2", usedBy: "hannah"),
        Device("lt-0106", "James's laptop.", "Dell", "Latitude 7450", "Windows 11", "24H2", usedBy: "james"),
        Device("lt-0107", "Aisha's laptop.", "Dell", "Latitude 7450", "Windows 11", "24H2", usedBy: "aisha"),
        Device("lt-0108", "Ingrid's laptop.", "Lenovo", "ThinkPad X1 Carbon", "Windows 11", "24H2", usedBy: "ingrid"),
        new("lt-0201", "computer", "computer", "lt-0201", "Spare laptop, ready to hand out.", "service-desk", CiStatus.Inactive,
            d => Hardware(Common(d, null, "tier_4", owner: null, "Stores", stage: "in_stock"), "lt-0201", "Lenovo", "ThinkPad T14", ip: null, mac: null)
                .With("operating_system", "Windows 11").With("os_version", "24H2")),
        new("lt-0001", "computer", "computer", "lt-0001", "Old laptop, decommissioned.", "service-desk", CiStatus.Retired,
            d => Common(d, null, "tier_4", owner: null, "Stores", stage: "awaiting_disposal").With("manufacturer", "Lenovo").With("model", "ThinkPad T480").With("serial_number", "PF-0001-OLD")
                .With("in_service_on", "2019-04-01").With("retired_on", "2026-06-30")),

        new("mob-0301", "mobile_device", "mobile_device", "mob-0301", "Hannah's phone.", "service-desk", CiStatus.Active,
            d => Hardware(Common(d, null, "tier_4", owner: null, "London office"), "mob-0301", "Apple", "iPhone 16", ip: null, mac: null)
                .With("operating_system", "iOS").With("os_version", "18.2").With("disk_gb", 128).With("phone_number", "+44 20 7946 0301")
                .With("used_by", d.Get(SampleDataSet.Kinds.Person, "hannah").ToString())),
        new("hv-01", "hypervisor_host", "hypervisor_host", "hv-01", "Runs the virtual servers in the London DC.", "server-team", CiStatus.Active,
            d => Hardware(Common(d, "production", "tier_1", owner: null, "London DC"), "hv-01", "Dell", "PowerEdge R760", "10.10.1.5", "00:1a:2b:3c:4d:71")
                .With("cpu_count", 64).With("memory_gb", 1024).With("disk_gb", 15360).With("is_virtual", false)
                .With("hypervisor", "VMware ESXi 8").With("cluster_name", "london-01").With("support_ends_on", "2027-10-11")),
        new("cloud-cdn", "cloud_resource", "cloud_resource", "website-cdn", "Content delivery for the public website.", "applications", CiStatus.Active,
            d => Common(d, "production", "tier_2", owner: "manager", "Global")
                .With("cloud_provider", "azure").With("cloud_account", "Noetrum Production").With("resource_type", "Microsoft.Cdn/profiles")),
        new("cert-website", "certificate", "certificate", "www.noetrum.test", "TLS certificate of the public website.", "applications", CiStatus.Active,
            d => Common(d, "production", "tier_1", owner: "manager", location: null)
                .With("subject", "CN=www.noetrum.test").With("issuer", "Example CA").With("expires_on", "2027-03-31")),
    ];

    private static readonly (string Source, RelationshipKind Kind, string Target)[] Relationships =
    [
        ("svc-email", RelationshipKind.DependsOn, "app-mail"),
        ("svc-payroll", RelationshipKind.DependsOn, "app-payroll"),
        ("svc-website", RelationshipKind.DependsOn, "app-cms"),
        ("svc-vpn", RelationshipKind.DependsOn, "vpn-gw-01"),
        ("app-payroll", RelationshipKind.RunsOn, "srv-app-01"),
        ("app-payroll", RelationshipKind.DependsOn, "db-payroll"),
        ("db-payroll", RelationshipKind.RunsOn, "srv-db-01"),
        ("app-cms", RelationshipKind.RunsOn, "srv-web-01"),
        ("srv-app-01", RelationshipKind.ConnectedTo, "sw-core-01"),
        ("srv-db-01", RelationshipKind.ConnectedTo, "sw-core-01"),
        ("srv-web-01", RelationshipKind.ConnectedTo, "sw-core-01"),
        ("sw-core-01", RelationshipKind.ConnectedTo, "fw-edge-01"),
        ("vpn-gw-01", RelationshipKind.ConnectedTo, "fw-edge-01"),
        ("svc-files", RelationshipKind.DependsOn, "srv-file-01"),
        ("svc-crm", RelationshipKind.DependsOn, "app-crm"),
        ("svc-wifi", RelationshipKind.DependsOn, "ap-office-01"),
        ("svc-wifi", RelationshipKind.DependsOn, "ap-office-02"),
        ("svc-website", RelationshipKind.DependsOn, "lb-web-01"),
        ("app-cms", RelationshipKind.DependsOn, "db-cms"),
        ("app-cms", RelationshipKind.RunsOn, "srv-web-02"),
        ("app-payroll-test", RelationshipKind.RunsOn, "srv-app-01"),
        ("lb-web-01", RelationshipKind.ConnectedTo, "fw-edge-01"),
        ("srv-web-02", RelationshipKind.ConnectedTo, "sw-core-01"),
        ("srv-file-01", RelationshipKind.ConnectedTo, "sw-core-01"),
        ("srv-backup-01", RelationshipKind.ConnectedTo, "sw-core-01"),
        ("srv-mon-01", RelationshipKind.ConnectedTo, "sw-core-01"),
        ("sw-office-01", RelationshipKind.ConnectedTo, "sw-core-01"),
        ("ap-office-01", RelationshipKind.ConnectedTo, "sw-office-01"),
        ("ap-office-02", RelationshipKind.ConnectedTo, "sw-office-01"),
        ("lt-0105", RelationshipKind.Uses, "svc-crm"),
        ("lt-0106", RelationshipKind.Uses, "svc-crm"),
        ("lt-0101", RelationshipKind.Uses, "svc-vpn"),
        ("lt-0102", RelationshipKind.Uses, "svc-vpn"),
        ("srv-app-01", RelationshipKind.HostedOn, "hv-01"),
        ("srv-web-01", RelationshipKind.HostedOn, "hv-01"),
        ("srv-web-02", RelationshipKind.HostedOn, "hv-01"),
        ("srv-mon-01", RelationshipKind.HostedOn, "hv-01"),
        ("hv-01", RelationshipKind.ConnectedTo, "sw-core-01"),
        ("svc-website", RelationshipKind.DependsOn, "cloud-cdn"),
        ("svc-website", RelationshipKind.Uses, "cert-website"),
    ];

    public int Order => 20;

    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => db.Items.AnyAsync(cancellationToken);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        var now = timeProvider.GetUtcNow();

        foreach (var sample in Items)
        {
            Guid? group = sample.SupportGroup is null ? null : data.Get(SampleDataSet.Kinds.Group, sample.SupportGroup);
            var item = new ConfigurationItem(OrderedIds.Next(now), sample.TypeKey, sample.CoreTypeKey, sample.Name, sample.Description, sample.Status, group, sample.Ext(data), now);
            db.Items.Add(item);
            data.Add(SampleDataSet.Kinds.ConfigurationItem, sample.Key, item.Id);
        }

        foreach (var (source, kind, target) in Relationships)
        {
            db.Relationships.Add(new CiRelationship(
                OrderedIds.Next(now), data.Get(SampleDataSet.Kinds.ConfigurationItem, source), kind, data.Get(SampleDataSet.Kinds.ConfigurationItem, target), now));
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static SampleItem Service(string key, string name, string description, string group, bool customerFacing, string hours) =>
        new(key, "business_service", "business_service", name, description, group, CiStatus.Active,
            d => Common(d, "production", customerFacing ? "tier_1" : "tier_2", owner: "manager", location: null)
                .With("customer_facing", customerFacing).With("service_hours", hours)
                .With("rto_minutes", customerFacing ? 60 : 240).With("rpo_minutes", customerFacing ? 15 : 60));

    private static SampleItem Server(string name, string description, string criticality, string os, string osVersion, string ip, string mac, int cpus, int memoryGb, bool isVirtual) =>
        new(name, "server", "server", name, description, "server-team", CiStatus.Active,
            d => Hardware(Common(d, "production", criticality, owner: null, "London DC"), name, isVirtual ? "VMware" : "Dell", isVirtual ? "Virtual machine" : "PowerEdge R760", ip, mac)
                .With("operating_system", os).With("os_version", osVersion)
                .With("cpu_count", cpus).With("memory_gb", memoryGb).With("is_virtual", isVirtual));

    private static SampleItem Network(string name, string description, string role, string manufacturer, string model, string firmware, string ip, string mac) =>
        new(name, "network_device", "network_device", name, description, "network", CiStatus.Active,
            d => Hardware(Common(d, "production", "tier_1", owner: null, "London DC"), name, manufacturer, model, ip, mac)
                .With("network_role", role).With("firmware_version", firmware));

    private static SampleItem Device(string name, string description, string manufacturer, string model, string os, string osVersion, string usedBy) =>
        new(name, "computer", "computer", name, description, "service-desk", CiStatus.Active,
            d => Hardware(Common(d, null, "tier_4", owner: null, "London office"), name, manufacturer, model, ip: null, mac: null)
                .With("operating_system", os).With("os_version", osVersion)
                .With("used_by", d.Get(SampleDataSet.Kinds.Person, usedBy).ToString()));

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

    private static JsonObject Hardware(JsonObject ext, string name, string manufacturer, string model, string? ip, string? mac)
    {
        // Stable, readable fake identifiers derived from the name.
        var suffix = name.Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        ext["asset_tag"] = $"AT-{suffix}";
        ext["serial_number"] = $"SN-{suffix}-2025";
        ext["manufacturer"] = manufacturer;
        ext["model"] = model;
        ext["host_name"] = $"{name}.noetrum.test";
        if (ip is not null)
        {
            ext["ip_address"] = ip;
        }

        if (mac is not null)
        {
            ext["mac_address"] = mac;
        }

        ext["purchased_on"] = "2025-03-01";
        ext["warranty_expires_on"] = "2028-02-29";
        return ext;
    }
}

internal static class SampleJson
{
    public static JsonObject With(this JsonObject ext, string key, JsonNode? value)
    {
        ext[key] = value;
        return ext;
    }
}

/// <summary>Links sample tickets to the configuration items they're about, once the tickets exist.</summary>
internal sealed class CmdbSampleLinks(CmdbDbContext db, TimeProvider timeProvider) : ISampleDataLoader
{
    internal static readonly (string WorkItem, string Item)[] Links =
    [
        ("vpn-outage", "svc-vpn"),
        ("vpn-outage", "vpn-gw-01"),
        ("vpn-disconnects", "vpn-gw-01"),
        ("vpn-problem", "vpn-gw-01"),
        ("payroll-slow", "app-payroll"),
        ("payroll-slow", "db-payroll"),
        ("laptop-screen", "lt-0101"),
        ("firewall-upgrade", "fw-edge-01"),
        ("db-patching", "srv-db-01"),
        ("wifi-floor-2", "ap-office-02"),
        ("wifi-guests", "svc-wifi"),
        ("files-full", "srv-file-01"),
        ("files-restore", "srv-backup-01"),
        ("crm-login", "app-crm"),
        ("crm-export", "app-crm"),
        ("mail-delay", "app-mail"),
        ("payslip-missing", "app-payroll"),
        ("backup-failed", "srv-backup-01"),
        ("laptop-battery", "lt-0104"),
        ("laptop-slow", "lt-0106"),
        ("website-slow", "lb-web-01"),
        ("website-cert", "svc-website"),
        ("crm-problem", "app-crm"),
        ("payroll-upgrade", "app-payroll"),
        ("web-server-added", "srv-web-02"),
        ("website-down", "svc-website"),
        ("website-down", "srv-web-01"),
    ];

    public int Order => 40;

    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        var now = timeProvider.GetUtcNow();
        var by = data.Get(SampleDataSet.Kinds.Person, "agent");
        foreach (var (workItem, item) in Links)
        {
            db.WorkItemLinks.Add(new WorkItemLink(OrderedIds.Next(now), data.Get(SampleDataSet.Kinds.WorkItem, workItem), data.Get(SampleDataSet.Kinds.ConfigurationItem, item), by, now));
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
