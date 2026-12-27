using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.Metadata.Data;

/// <summary>
/// The attributes most CMDBs record (environment, criticality, owners, lifecycle; serial numbers and network addresses for
/// hardware; versions for software), as extension fields on the core configuration item types, with the value lists
/// they use. They're ordinary fields, so forms, validation, CSV import, identification rules and metadata packages
/// handle them like any other. Also adds the service catalog's category list, for the same reason.
/// </summary>
/// <remarks>
/// Added at startup rather than by a migration because an administrator may already have a field or list with the
/// same key: an existing one is left alone (and used), and a field whose key is taken elsewhere in the type's
/// hierarchy is skipped with a warning instead of stopping the upgrade.
/// </remarks>
internal sealed partial class BuiltInCiFields(
    MetadataDbContext db,
    TypeRegistry registry,
    MetadataService metadata,
    TimeProvider timeProvider,
    ILogger<BuiltInCiFields> logger) : IStartupSeed
{
    internal sealed record BuiltInList(string Key, string Name, string Description, (string Key, string Label)[] Values);

    internal sealed record BuiltInField(string TypeKey, AddFieldRequest Request);

    public const string EnvironmentList = "ci_environment";
    public const string CriticalityList = "ci_criticality";
    public const string NetworkRoleList = "ci_network_role";
    public const string LifecycleStageList = "ci_lifecycle_stage";
    public const string DataClassificationList = "ci_data_classification";
    public const string CloudProviderList = "ci_cloud_provider";

    internal static readonly BuiltInList[] Lists =
    [
        new(EnvironmentList, "CI environment", "Where a configuration item runs.",
        [
            ("production", "Production"),
            ("staging", "Staging"),
            ("test", "Test"),
            ("development", "Development"),
            ("disaster_recovery", "Disaster recovery"),
        ]),
        new(CriticalityList, "Business criticality", "How much the business depends on a configuration item.",
        [
            ("tier_1", "1 - Mission critical"),
            ("tier_2", "2 - Business critical"),
            ("tier_3", "3 - Business operational"),
            ("tier_4", "4 - Administrative"),
        ]),
        new(LifecycleStageList, "CI lifecycle stage", "Where a configuration item is between being planned and disposed of.",
        [
            ("planned", "Planned"),
            ("on_order", "On order"),
            ("in_stock", "In stock"),
            ("in_use", "In use"),
            ("in_maintenance", "In maintenance"),
            ("awaiting_disposal", "Awaiting disposal"),
            ("disposed", "Disposed"),
        ]),
        new(DataClassificationList, "Data classification", "How sensitive the data an application or database holds is.",
        [
            ("public", "Public"),
            ("internal", "Internal"),
            ("confidential", "Confidential"),
            ("restricted", "Restricted"),
        ]),
        new(CloudProviderList, "Cloud provider", "Who runs a cloud resource.",
        [
            ("azure", "Microsoft Azure"),
            ("aws", "Amazon Web Services"),
            ("gcp", "Google Cloud"),
            ("other", "Other"),
        ]),
        new(NetworkRoleList, "Network device role", "What a network device does.",
        [
            ("router", "Router"),
            ("switch", "Switch"),
            ("firewall", "Firewall"),
            ("load_balancer", "Load balancer"),
            ("wireless_access_point", "Wireless access point"),
            ("other", "Other"),
        ]),
        new(ReservedLists.CatalogCategory, "Service catalog category", "Groups the items people can request in the portal.",
        [
            ("hardware", "Hardware"),
            ("software", "Software"),
            ("access", "Access and accounts"),
            ("workplace", "Workplace"),
            ("other", "Other"),
        ]),
    ];

    private const string RtoDescription = "How long it may be down before it must be working again.";
    private const string RpoDescription = "How much recent data may be lost, as time before the failure.";

    internal static readonly BuiltInField[] Fields =
    [
        new(CoreTypes.ConfigurationItem, new("environment", "Environment", FieldType.Choice, ListKey: EnvironmentList, SortOrder: 10)),
        new(CoreTypes.ConfigurationItem, new("criticality", "Business criticality", FieldType.Choice, ListKey: CriticalityList, SortOrder: 20)),
        new(CoreTypes.ConfigurationItem, new("business_owner", "Business owner", FieldType.Person,
            Description: "Accountable for the item from the business side; the support group handles it day to day.", SortOrder: 30)),
        new(CoreTypes.ConfigurationItem, new("technical_owner", "Technical owner", FieldType.Person,
            Description: "The person who knows the item and decides on its upkeep.", SortOrder: 35)),
        new(CoreTypes.ConfigurationItem, new("location", "Location", FieldType.Text, Description: "Site, building, room or cloud region.", MaxLength: 200, SortOrder: 40)),
        new(CoreTypes.ConfigurationItem, new("lifecycle_stage", "Lifecycle stage", FieldType.Choice,
            Description: "More detail than the status, such as why an item is inactive.", ListKey: LifecycleStageList, SortOrder: 50)),
        new(CoreTypes.ConfigurationItem, new("in_service_on", "In service since", FieldType.Date, Description: "When it was installed or went live.", SortOrder: 60)),
        new(CoreTypes.ConfigurationItem, new("support_ends_on", "Support ends", FieldType.Date, Description: "When the maker or supplier stops supporting it.", SortOrder: 70)),
        new(CoreTypes.ConfigurationItem, new("retired_on", "Retired on", FieldType.Date, SortOrder: 80)),

        new(CoreTypes.Hardware, new("asset_tag", "Asset tag", FieldType.Text, MaxLength: 64, IsIndexed: true, SortOrder: 100)),
        new(CoreTypes.Hardware, new("serial_number", "Serial number", FieldType.Text, MaxLength: 100, IsIndexed: true, SortOrder: 110)),
        new(CoreTypes.Hardware, new("manufacturer", "Manufacturer", FieldType.Text, MaxLength: 100, SortOrder: 120)),
        new(CoreTypes.Hardware, new("model", "Model", FieldType.Text, MaxLength: 100, SortOrder: 130)),
        new(CoreTypes.Hardware, new("host_name", "Host name", FieldType.Text, Description: "Fully qualified domain name.", MaxLength: 255, IsIndexed: true, SortOrder: 140)),
        new(CoreTypes.Hardware, new("ip_address", "IP address", FieldType.Text, Description: "Primary IPv4 or IPv6 address.", MaxLength: 45, IsIndexed: true, SortOrder: 150)),
        new(CoreTypes.Hardware, new("mac_address", "MAC address", FieldType.Text, Description: "Primary network interface.", MaxLength: 17, IsIndexed: true, SortOrder: 160)),
        new(CoreTypes.Hardware, new("purchased_on", "Purchased", FieldType.Date, SortOrder: 170)),
        new(CoreTypes.Hardware, new("warranty_expires_on", "Warranty expires", FieldType.Date, SortOrder: 180)),

        new(CoreTypes.Computer, new("used_by", "Used by", FieldType.Person, Description: "The person the device is issued to.", SortOrder: 200)),
        new(CoreTypes.Computer, new("operating_system", "Operating system", FieldType.Text, MaxLength: 100, SortOrder: 210)),
        new(CoreTypes.Computer, new("os_version", "OS version", FieldType.Text, MaxLength: 50, SortOrder: 220)),
        new(CoreTypes.Computer, new("disk_gb", "Disk (GB)", FieldType.WholeNumber, Description: "Total storage.", SortOrder: 230)),

        new(CoreTypes.MobileDevice, new("imei", "IMEI", FieldType.Text, MaxLength: 17, IsIndexed: true, SortOrder: 300)),
        new(CoreTypes.MobileDevice, new("phone_number", "Phone number", FieldType.Text, MaxLength: 32, SortOrder: 310)),

        new(CoreTypes.Server, new("cpu_count", "CPU cores", FieldType.WholeNumber, SortOrder: 300)),
        new(CoreTypes.Server, new("memory_gb", "Memory (GB)", FieldType.WholeNumber, SortOrder: 310)),
        new(CoreTypes.Server, new("is_virtual", "Virtual machine", FieldType.Boolean, SortOrder: 320)),

        new(CoreTypes.HypervisorHost, new("hypervisor", "Hypervisor", FieldType.Text, Description: "For example VMware ESXi 8 or Hyper-V 2025.", MaxLength: 100, SortOrder: 400)),
        new(CoreTypes.HypervisorHost, new("cluster_name", "Cluster", FieldType.Text, MaxLength: 100, SortOrder: 410)),

        new(CoreTypes.NetworkDevice, new("network_role", "Role", FieldType.Choice, ListKey: NetworkRoleList, SortOrder: 300)),
        new(CoreTypes.NetworkDevice, new("firmware_version", "Firmware version", FieldType.Text, MaxLength: 50, SortOrder: 310)),

        new(CoreTypes.Application, new("vendor", "Vendor", FieldType.Text, MaxLength: 100, SortOrder: 100)),
        new(CoreTypes.Application, new("version", "Version", FieldType.Text, MaxLength: 50, SortOrder: 110)),
        new(CoreTypes.Application, new("url", "URL", FieldType.Text, Description: "Where people reach it, for web applications.", MaxLength: 2048, SortOrder: 120)),
        new(CoreTypes.Application, new("data_classification", "Data classification", FieldType.Choice, ListKey: DataClassificationList, SortOrder: 130)),
        new(CoreTypes.Application, new("rto_minutes", "Recovery time objective (minutes)", FieldType.WholeNumber, Description: RtoDescription, SortOrder: 140)),
        new(CoreTypes.Application, new("rpo_minutes", "Recovery point objective (minutes)", FieldType.WholeNumber, Description: RpoDescription, SortOrder: 150)),

        new(CoreTypes.Database, new("database_engine", "Engine", FieldType.Text, Description: "For example PostgreSQL 17 or SQL Server 2022.", MaxLength: 100, SortOrder: 200)),

        new(CoreTypes.BusinessService, new("customer_facing", "Customer facing", FieldType.Boolean, SortOrder: 100)),
        new(CoreTypes.BusinessService, new("service_hours", "Service hours", FieldType.Text, Description: "When the service is supported, for example 24x7 or weekdays 08:00-18:00.", MaxLength: 200, SortOrder: 110)),
        new(CoreTypes.BusinessService, new("rto_minutes", "Recovery time objective (minutes)", FieldType.WholeNumber, Description: RtoDescription, SortOrder: 120)),
        new(CoreTypes.BusinessService, new("rpo_minutes", "Recovery point objective (minutes)", FieldType.WholeNumber, Description: RpoDescription, SortOrder: 130)),

        new(CoreTypes.CloudResource, new("cloud_provider", "Provider", FieldType.Choice, ListKey: CloudProviderList, SortOrder: 100)),
        new(CoreTypes.CloudResource, new("cloud_account", "Account or subscription", FieldType.Text, MaxLength: 200, SortOrder: 110)),
        new(CoreTypes.CloudResource, new("resource_type", "Resource type", FieldType.Text, Description: "The provider's name for it, for example Microsoft.Web/sites.", MaxLength: 200, SortOrder: 120)),
        new(CoreTypes.CloudResource, new("resource_id", "Resource ID", FieldType.Text, Description: "The provider's own id, such as an Azure resource ID or an ARN.", MaxLength: 1000, IsIndexed: true, SortOrder: 130)),

        new(CoreTypes.Certificate, new("subject", "Subject", FieldType.Text, Description: "The name or names it is issued to.", MaxLength: 1000, SortOrder: 100)),
        new(CoreTypes.Certificate, new("issuer", "Issuer", FieldType.Text, MaxLength: 200, SortOrder: 110)),
        new(CoreTypes.Certificate, new("thumbprint", "Thumbprint", FieldType.Text, MaxLength: 128, IsIndexed: true, SortOrder: 120)),
        new(CoreTypes.Certificate, new("expires_on", "Expires", FieldType.Date, SortOrder: 130)),
    ];

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var changed = await AddMissingListsAsync(cancellationToken);
        if (changed)
        {
            registry.Invalidate();
        }

        var existing = (await db.Fields.AsNoTracking().Select(f => new { f.TypeKey, f.Key }).ToListAsync(cancellationToken))
            .Select(f => (f.TypeKey, f.Key))
            .ToHashSet();
        var missing = Fields.Where(f => !existing.Contains((f.TypeKey, f.Request.Key))).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        var hierarchy = await registry.GetAsync(cancellationToken);
        var added = 0;
        foreach (var builtIn in missing)
        {
            if (hierarchy.TryGet(builtIn.TypeKey, out var type) && !type.IsCore)
            {
                LogFieldSkipped(logger, builtIn.Request.Key, builtIn.TypeKey, "an administrator defined a type with this key before the built-in one existed.");
                continue;
            }

            var planned = metadata.PlanField(builtIn.TypeKey, builtIn.Request, hierarchy);
            if (planned.Value is not { } field)
            {
                LogFieldSkipped(logger, builtIn.Request.Key, builtIn.TypeKey, Describe(planned.Error));
                continue;
            }

            db.Fields.Add(field);
            if (await SaveAsync(cancellationToken))
            {
                added++;
            }
        }

        if (added > 0)
        {
            registry.Invalidate();
            LogFieldsAdded(logger, added);
        }
    }

    private async Task<bool> AddMissingListsAsync(CancellationToken cancellationToken)
    {
        var keys = Lists.Select(l => l.Key).ToArray();
        var present = await db.ValueLists.AsNoTracking().Where(l => keys.Contains(l.Key)).Select(l => l.Key).ToListAsync(cancellationToken);
        var changed = false;
        foreach (var builtIn in Lists.Where(l => !present.Contains(l.Key)))
        {
            var id = OrderedIds.Next(timeProvider.GetUtcNow());
            var list = new ValueList(id, builtIn.Key, builtIn.Name) { Description = builtIn.Description };
            list.Items.AddRange(builtIn.Values.Select((v, i) => new ValueListItem(OrderedIds.Next(timeProvider.GetUtcNow()), id, v.Key, v.Label) { SortOrder = i }));
            db.ValueLists.Add(list);
            if (await SaveAsync(cancellationToken))
            {
                changed = true;
                LogListAdded(logger, builtIn.Key);
            }
        }

        return changed;
    }

    private static string Describe(MetadataError? error) =>
        error is null ? "invalid" : string.Join(" ", error.Errors.SelectMany(e => e.Value));

    private async Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another instance starting at the same time added it first.
            db.ChangeTracker.Clear();
            return false;
        }
    }

    [LoggerMessage(EventId = 3250, Level = LogLevel.Information, Message = "Added built-in value list {ListKey}")]
    private static partial void LogListAdded(ILogger logger, string listKey);

    [LoggerMessage(EventId = 3251, Level = LogLevel.Information, Message = "Added {Count} built-in configuration item fields")]
    private static partial void LogFieldsAdded(ILogger logger, int count);

    [LoggerMessage(EventId = 3252, Level = LogLevel.Warning, Message = "Built-in field {FieldKey} wasn't added to type {TypeKey}: {Reason}")]
    private static partial void LogFieldSkipped(ILogger logger, string fieldKey, string typeKey, string reason);
}
