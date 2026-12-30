using Noetrum.Modules.Cmdb.Domain;

namespace Noetrum.Modules.Cmdb.Application;

/// <param name="Name">As the system lists it, without the version where possible.</param>
public sealed record DiscoveredSoftware(string Name, string? Version = null, string? Publisher = null);

/// <param name="ExternalId">The reporter's own id for the device, which must have been reported before.</param>
/// <param name="Software">Everything that's installed, up to 10,000 entries. What an earlier report had and this one doesn't is removed.</param>
public sealed record ReportSoftwareRequest(string ExternalId, IReadOnlyList<DiscoveredSoftware> Software);

/// <param name="Installed">Programs the device has now. Duplicates and entries without a usable name don't count.</param>
public sealed record ReportSoftwareResponse(Guid ItemId, int Installed, int Added, int Removed);

/// <param name="ReportedAt">When the software was last reported; null if it never was.</param>
/// <param name="Source">The client id of the integration that reported it.</param>
public sealed record ItemSoftwareDto(DateTimeOffset? ReportedAt, string? Source, IReadOnlyList<ItemSoftwareEntry> Items);

public sealed record ItemSoftwareEntry(Guid SoftwareId, string Name, string? Publisher, string? Version, DateTimeOffset FirstSeenAt);

/// <param name="Devices">Configuration items that have it, in any version, without retired ones.</param>
public sealed record SoftwareSummary(Guid Id, string Name, string? Publisher, int Devices);

/// <param name="Next">Pass as <c>after</c> for the next page; null on the last.</param>
public sealed record SoftwarePage(IReadOnlyList<SoftwareSummary> Items, Guid? Next);

public sealed record SoftwareVersionCount(string? Version, int Devices);

/// <param name="Versions">The most common first, at most 200.</param>
public sealed record SoftwareDetail(Guid Id, string Name, string? Publisher, int Devices, IReadOnlyList<SoftwareVersionCount> Versions);

public sealed record SoftwareDevice(Guid ItemId, string Name, string TypeKey, CiStatus Status, string? Version, DateTimeOffset FirstSeenAt);

/// <param name="Next">Pass as <c>after</c> for the next page; null on the last.</param>
public sealed record SoftwareDevicePage(IReadOnlyList<SoftwareDevice> Items, Guid? Next);
