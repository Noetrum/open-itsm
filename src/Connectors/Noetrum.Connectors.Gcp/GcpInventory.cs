using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Client.Models;
using Noetrum.Connectors.Devices;

namespace Noetrum.Connectors.Gcp;

/// <summary>The Compute Engine instances in one or more Google Cloud projects.</summary>
internal sealed partial class GcpInventory(ComputeClient compute, IOptions<GcpOptions> options, ILogger<GcpInventory> logger) : IInventory
{
    /// <summary>Systems by the start of the license that comes with their image, the more specific ones first.</summary>
    private static readonly (string License, string Name)[] Systems =
    [
        ("windows", "Windows"), ("debian", "Debian"), ("ubuntu", "Ubuntu"), ("rhel", "Red Hat Enterprise Linux"), ("centos", "CentOS"), ("rocky", "Rocky Linux"),
        ("almalinux", "AlmaLinux"), ("sles", "SUSE Linux Enterprise Server"), ("opensuse", "openSUSE"), ("oracle-linux", "Oracle Linux"), ("fedora", "Fedora"),
        ("cos", "Container-Optimized OS"),
    ];

    /// <summary>A project that can't be read ends the run: without it, its instances would count as gone.</summary>
    public async Task<Inventory> ReadAsync(CancellationToken cancellationToken)
    {
        var devices = new List<DiscoveredDevice>();
        foreach (var project in options.Value.Projects.Distinct(StringComparer.Ordinal))
        {
            var instances = await compute.GetInstancesAsync(project, cancellationToken);
            LogRead(logger, instances.Count, project);

            var memory = new Dictionary<(string Zone, string Type), long>();
            foreach (var (zone, type) in instances.Select(i => (Zone: LastPart(i.Zone), Type: LastPart(i.MachineType))).Distinct())
            {
                memory[(zone, type)] = (await compute.GetMachineTypeAsync(project, zone, type, cancellationToken))?.MemoryMb ?? 0;
            }

            devices.AddRange(instances.Select(i => ToDevice(i, project, memory[(LastPart(i.Zone), LastPart(i.MachineType))], options.Value)));
        }

        return Inventory.Of(devices);
    }

    internal static DiscoveredDevice ToDevice(GcpInstance instance, string project, long memoryMb, GcpOptions options)
    {
        var type = LastPart(instance.MachineType);
        var network = instance.NetworkInterfaces is [var first, ..] ? first : null;
        var disk = (instance.Disks ?? []).Sum(d => d.DiskSizeGb);
        return new DiscoveredDevice
        {
            // The id is never used again; a name is, when an instance is replaced.
            ExternalId = $"gcp:{project}:{instance.Id}",
            TypeKey = options.ServerType,
            Name = instance.Name,
            HostName = Known(instance.Hostname) ?? InternalName(instance, project, options.InternalDns),
            Manufacturer = "Google Compute Engine",
            Model = type,
            OperatingSystem = OperatingSystem(instance),
            IpAddress = Known(network?.NetworkIp) ?? Known(network?.Ipv6Address),
            MemoryGb = memoryMb >= 1024 ? (long)Math.Round(memoryMb / 1024.0) : null,
            DiskGb = disk > 0 ? disk : null,

            // On bare metal the instance is the whole computer.
            IsVirtual = !type.EndsWith("-metal", StringComparison.Ordinal),
        };
    }

    private static string? InternalName(GcpInstance instance, string project, InternalDns dns)
    {
        // The domain of a project in front of its id comes after it in a name: example.com:web is web.example.com.
        var domain = project.Split(':') is [var organisation, var id] ? $"{id}.{organisation}" : project;
        return dns switch
        {
            InternalDns.Zonal => $"{instance.Name}.{LastPart(instance.Zone)}.c.{domain}.internal",
            InternalDns.Global => $"{instance.Name}.c.{domain}.internal",
            _ => null,
        };
    }

    /// <summary>Google knows which image the boot disk came from, rather than what's installed now.</summary>
    private static string? OperatingSystem(GcpInstance instance)
    {
        var boot = instance.Disks?.FirstOrDefault(d => d.Boot);
        foreach (var license in (boot?.Licenses ?? []).Select(LastPart))
        {
            if (Systems.FirstOrDefault(s => license.StartsWith(s.License, StringComparison.Ordinal)).Name is { } name)
            {
                return name;
            }
        }

        return boot?.GuestOsFeatures?.Any(f => f.Type == "WINDOWS") == true ? "Windows" : null;
    }

    private static string LastPart(string url) => url[(url.LastIndexOf('/') + 1)..];

    private static string? Known(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [LoggerMessage(EventId = 580, Level = LogLevel.Information, Message = "Read {Count} instances in {Project}")]
    private static partial void LogRead(ILogger logger, int count, string project);
}
