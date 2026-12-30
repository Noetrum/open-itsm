namespace Noetrum.Modules.Cmdb.Application;

/// <summary>What a collector or agent found out about a device. Leave out what isn't known: it's kept as it is.</summary>
/// <param name="ExternalId">The reporter's own id for the device. It must stay the same between reports, also when the address or name changes.</param>
/// <param name="TypeKey">
/// <c>hardware</c>'s derived types, such as <c>computer</c>, <c>server</c> or <c>network_device</c>. It counts when the device is first
/// reported; an item that is already linked keeps its type.
/// </param>
/// <param name="Name">Needed the first time a device is reported.</param>
/// <param name="SerialNumber">Placeholders that makers leave in, such as "To be filled by O.E.M.", are ignored.</param>
/// <param name="HostName">Fully qualified where possible.</param>
/// <param name="IpAddress">The primary IPv4 or IPv6 address. Loopback and link-local addresses are ignored.</param>
/// <param name="MacAddress">The primary network interface's, in any common notation.</param>
/// <param name="NetworkRole">A value of the network role list, such as <c>switch</c>.</param>
public sealed record DiscoveredDevice(
    string ExternalId,
    string TypeKey,
    string? Name = null,
    string? SerialNumber = null,
    string? Manufacturer = null,
    string? Model = null,
    string? HostName = null,
    string? IpAddress = null,
    string? MacAddress = null,
    string? OperatingSystem = null,
    string? OsVersion = null,
    long? DiskGb = null,
    long? CpuCores = null,
    long? MemoryGb = null,
    bool? IsVirtual = null,
    string? Hypervisor = null,
    string? NetworkRole = null,
    string? FirmwareVersion = null);

/// <param name="Devices">Up to 100 devices, each once.</param>
public sealed record ReportDevicesRequest(IReadOnlyList<DiscoveredDevice> Devices);

/// <param name="ExternalIds">Up to 100 ids of devices that are gone, not merely unreachable for a while.</param>
/// <param name="MakeInactive">Also make the items Inactive until they're reported again. Otherwise only the time is recorded.</param>
public sealed record ReportMissingDevicesRequest(IReadOnlyList<string> ExternalIds, bool MakeInactive = false);
