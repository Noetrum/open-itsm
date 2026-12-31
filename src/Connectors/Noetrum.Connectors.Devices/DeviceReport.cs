using Noetrum.Client.Models;

namespace Noetrum.Connectors.Devices;

/// <summary>A finding as Noetrum's discovery API takes it.</summary>
internal static class DeviceReport
{
    public static DiscoveredDevice Create(string externalId, Finding finding, string? address, string type)
    {
        return new DiscoveredDevice
        {
            ExternalId = externalId,
            TypeKey = type,
            Name = ShortName(finding.HostName) ?? $"{finding.Manufacturer} {finding.Model} {finding.SerialNumber ?? finding.MacAddress ?? address}".Trim(),
            SerialNumber = finding.SerialNumber,
            Manufacturer = finding.Manufacturer,
            Model = finding.Model,
            HostName = finding.HostName,
            IpAddress = address,
            MacAddress = finding.MacAddress,
            OperatingSystem = finding.OperatingSystem,
            OsVersion = finding.OsVersion,
            DiskGb = finding.DiskGb,
            CpuCores = finding.CpuCores,
            MemoryGb = finding.MemoryGb,
            IsVirtual = finding.IsVirtual,
            NetworkRole = finding.NetworkRole,
            FirmwareVersion = finding.FirmwareVersion,
        };
    }

    /// <summary>The name without its domain; null for names that every fresh installation has.</summary>
    public static string? ShortName(string? hostName)
    {
        var name = hostName?.Trim().Split('.')[0];
        return string.IsNullOrEmpty(name) || string.Equals(name, "localhost", StringComparison.OrdinalIgnoreCase) ? null : name;
    }
}
