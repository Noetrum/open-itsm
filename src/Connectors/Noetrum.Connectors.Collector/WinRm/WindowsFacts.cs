using System.Globalization;
using System.Net;

namespace Noetrum.Connectors.Collector.WinRm;

/// <summary>What a Windows computer is asked, and how its answers are read.</summary>
internal static class WindowsFacts
{
    private static readonly string[] VirtualModels = ["virtual", "vmware", "kvm", "qemu", "hvm domu", "google compute engine", "openstack"];

    /// <param name="read">Reads a WMI class; empty when the account may not.</param>
    /// <param name="scanned">The address the computer was reached at, to find its network adapter.</param>
    public static async Task<Finding> ReadAsync(Func<string, Task<IReadOnlyList<WmiObject>>> read, IPAddress scanned)
    {
        async Task<WmiObject?> First(string className) => await read(className) is [var first, ..] ? first : null;

        var system = await First("Win32_OperatingSystem");
        var computer = await First("Win32_ComputerSystem");
        var bios = await First("Win32_BIOS");
        var product = await First("Win32_ComputerSystemProduct");
        var processors = await read("Win32_Processor");
        var disks = await read("Win32_DiskDrive");
        var adapters = await read("Win32_NetworkAdapterConfiguration");

        var (manufacturer, model) = (computer?["Manufacturer"], computer?["Model"]);
        return new Finding
        {
            // 1 is a workstation; domain controllers are 2 and other servers 3.
            Kind = system?["ProductType"] switch { "1" => DeviceKind.Computer, null => null, _ => DeviceKind.Server },
            SerialNumber = bios?["SerialNumber"],
            MachineId = product?["UUID"],
            MacAddress = adapters.FirstOrDefault(a => a.All("IPAddress").Any(i => IPAddress.TryParse(i, out var own) && own.Equals(scanned)))?["MACAddress"]
                ?? adapters.FirstOrDefault(a => a["IPEnabled"] == "true")?["MACAddress"],
            HostName = HostName(computer),
            Manufacturer = manufacturer,
            Model = model,
            OperatingSystem = system?["Caption"],
            OsVersion = system?["Version"],
            DiskGb = Positive((long)Math.Round(disks.Where(d => d["InterfaceType"] != "USB").Sum(d => Number(d["Size"])) / 1e9)),
            CpuCores = Positive((long)processors.Sum(p => Number(p["NumberOfCores"]))),
            MemoryGb = Positive((long)Math.Ceiling(Number(computer?["TotalPhysicalMemory"]) / 1073741824)),
            IsVirtual = model is null ? null : VirtualModels.Any(v => $"{manufacturer} {model}".Contains(v, StringComparison.OrdinalIgnoreCase)),
        };
    }

    private static string? HostName(WmiObject? computer)
    {
        var name = computer?["DNSHostName"] ?? computer?["Name"];

        // Outside a domain, "Domain" is the workgroup.
        return name is not null && computer!["PartOfDomain"] == "true" && computer["Domain"] is { Length: > 0 } domain ? $"{name}.{domain}" : name;
    }

    private static double Number(string? value) => ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static long? Positive(long value) => value > 0 ? value : null;
}
