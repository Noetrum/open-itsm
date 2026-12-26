using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Cmdb.Data;

/// <summary>
/// A small service-based CMDB: four business services with the applications, databases, servers and network gear
/// behind them, and a few end-user devices. Extension values use the built-in configuration item fields.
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

        new("app-mail", "application", "application", "Mail server", "Hosted mail platform.", "applications", CiStatus.Active,
            d => Common(d, "production", "tier_2", owner: "manager", "Cloud (EU West)").With("vendor", "Contoso").With("version", "2026.1")),
        new("app-payroll", "application", "application", "Payroll application", "Runs payroll calculations and payslips.", "applications", CiStatus.Active,
            d => Common(d, "production", "tier_1", owner: "manager", "London DC").With("vendor", "Fabrikam").With("version", "12.4").With("url", "https://payroll.noetrum.test")),
        new("app-cms", "application", "application", "Website CMS", "Content management for the public website.", "applications", CiStatus.Active,
            d => Common(d, "production", "tier_2", owner: "manager", "Cloud (EU West)").With("vendor", "Open source").With("version", "6.2").With("url", "https://www.noetrum.test")),
        new("db-payroll", "database", "database", "payroll-db", "Payroll database.", "server-team", CiStatus.Active,
            d => Common(d, "production", "tier_1", owner: "manager", "London DC").With("vendor", "PostgreSQL Global Development Group").With("version", "17.2").With("database_engine", "PostgreSQL 17")),

        Server("srv-app-01", "Application server for payroll.", "tier_1", "Ubuntu Server", "24.04 LTS", "10.10.1.11", "00:1a:2b:3c:4d:11", cpus: 8, memoryGb: 32, isVirtual: true),
        Server("srv-db-01", "Database server for payroll.", "tier_1", "Ubuntu Server", "24.04 LTS", "10.10.1.21", "00:1a:2b:3c:4d:21", cpus: 16, memoryGb: 128, isVirtual: false),
        Server("srv-web-01", "Web server for the public website.", "tier_2", "Debian", "13", "10.10.2.11", "00:1a:2b:3c:4d:31", cpus: 4, memoryGb: 16, isVirtual: true),

        Network("fw-edge-01", "Edge firewall.", "firewall", "Fortinet", "FortiGate 200F", "7.4.5", "10.10.0.1", "00:1a:2b:3c:4d:01"),
        Network("sw-core-01", "Core switch, London DC.", "switch", "Cisco", "Catalyst 9300", "17.12", "10.10.0.2", "00:1a:2b:3c:4d:02"),
        Network("vpn-gw-01", "VPN gateway.", "router", "Fortinet", "FortiGate 100F", "7.4.5", "10.10.0.3", "00:1a:2b:3c:4d:03"),

        Device("lt-0101", "Uma's laptop.", "Lenovo", "ThinkPad T14", "Windows 11", "24H2", usedBy: "user"),
        Device("lt-0102", "Priya's laptop.", "Apple", "MacBook Air 13", "macOS", "15.2", usedBy: "priya"),
        Device("dt-0201", "Reception desktop.", "Dell", "OptiPlex 7020", "Windows 11", "24H2", usedBy: "tom"),
        new("lt-0001", "computer", "computer", "lt-0001", "Old laptop, decommissioned.", "service-desk", CiStatus.Retired,
            d => Common(d, null, "tier_4", owner: null, "Stores").With("manufacturer", "Lenovo").With("model", "ThinkPad T480").With("serial_number", "PF-0001-OLD")),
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
        ("lt-0101", RelationshipKind.Uses, "svc-vpn"),
        ("lt-0102", RelationshipKind.Uses, "svc-vpn"),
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
                .With("customer_facing", customerFacing).With("service_hours", hours));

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

    private static JsonObject Common(SampleDataSet data, string? environment, string criticality, string? owner, string? location)
    {
        var ext = new JsonObject { ["criticality"] = criticality };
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
        ("db-patch", "srv-db-01"),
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
            if (data.TryGet(SampleDataSet.Kinds.WorkItem, workItem, out var workItemId))
            {
                db.WorkItemLinks.Add(new WorkItemLink(OrderedIds.Next(now), workItemId, data.Get(SampleDataSet.Kinds.ConfigurationItem, item), by, now));
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
