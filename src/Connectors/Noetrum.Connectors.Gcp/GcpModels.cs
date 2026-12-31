using System.Text.Json.Serialization;

namespace Noetrum.Connectors.Gcp;

// Only what's needed is read from Google's answers. Instances also carry metadata, which can hold scripts and keys.

/// <param name="Items">By zone.</param>
/// <param name="Unreachables">What Google couldn't ask.</param>
internal sealed record GcpInstanceList(IReadOnlyDictionary<string, GcpZone>? Items = null, string? NextPageToken = null, GcpWarning? Warning = null, IReadOnlyList<string>? Unreachables = null);

internal sealed record GcpZone(IReadOnlyList<GcpInstance>? Instances = null, GcpWarning? Warning = null);

internal sealed record GcpWarning(string? Code);

/// <param name="Hostname">Only for instances that were given one of their own.</param>
/// <param name="Zone">A URL that ends with the zone's name, as <paramref name="MachineType"/> does with the type's.</param>
internal sealed record GcpInstance(
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] ulong Id,
    string Name,
    string Zone,
    string MachineType,
    string? Hostname = null,
    IReadOnlyList<GcpInterface>? NetworkInterfaces = null,
    IReadOnlyList<GcpDisk>? Disks = null);

internal sealed record GcpInterface([property: JsonPropertyName("networkIP")] string? NetworkIp = null, string? Ipv6Address = null);

internal sealed record GcpDisk(
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] long DiskSizeGb = 0,
    bool Boot = false,
    IReadOnlyList<string>? Licenses = null,
    IReadOnlyList<GcpOsFeature>? GuestOsFeatures = null);

internal sealed record GcpOsFeature(string? Type);

internal sealed record GcpMachineType(long MemoryMb = 0);
