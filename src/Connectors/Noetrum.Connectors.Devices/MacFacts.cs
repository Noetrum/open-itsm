using System.Globalization;

namespace Noetrum.Connectors.Devices;

/// <summary>What a Mac is asked, and how its answer is read.</summary>
internal static class MacFacts
{
    /// <summary>Only reads, and prints one <c>key=value</c> per line. Nothing in it needs root.</summary>
    public const string Script = """
        LC_ALL=C; PATH=/usr/sbin:/usr/bin:/sbin:/bin; export LC_ALL PATH
        echo "kernel=$(uname -s)"
        echo "host=$(scutil --get LocalHostName 2>/dev/null || uname -n)"
        echo "os=$(sw_vers -productName)"
        echo "version=$(sw_vers -productVersion)"
        echo "model=$(sysctl -n hw.model)"
        echo "cores=$(sysctl -n hw.physicalcpu)"
        echo "memory=$(sysctl -n hw.memsize)"
        echo "virtual=$(sysctl -n kern.hv_vmm_present 2>/dev/null)"
        ioreg -rd1 -c IOPlatformExpertDevice | sed -n 's/^ *"IOPlatformSerialNumber" = "\(.*\)"$/serial=\1/p; s/^ *"IOPlatformUUID" = "\(.*\)"$/machine=\1/p'
        diskutil info disk0 | sed -n 's/^ *Disk Size:.*(\([0-9]*\) Bytes).*/disk=\1/p'
        """;

    /// <returns>Null when it isn't a Mac.</returns>
    public static Finding? Read(string output)
    {
        var values = output.Split('\n').Select(l => l.Split('=', 2)).Where(l => l.Length == 2 && l[1].Trim().Length > 0)
            .GroupBy(l => l[0].Trim(), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First()[1].Trim(), StringComparer.Ordinal);
        if (values.GetValueOrDefault("kernel") != "Darwin")
        {
            return null;
        }

        return new Finding
        {
            Kind = DeviceKind.Computer,
            SerialNumber = values.GetValueOrDefault("serial"),
            MachineId = values.GetValueOrDefault("machine"),
            HostName = values.GetValueOrDefault("host"),
            Manufacturer = "Apple",
            Model = values.GetValueOrDefault("model"),
            OperatingSystem = values.GetValueOrDefault("os") ?? "macOS",
            OsVersion = values.GetValueOrDefault("version"),
            DiskGb = Positive(Math.Round(Number("disk") / 1e9)),
            CpuCores = Positive(Number("cores")),
            MemoryGb = Positive(Math.Ceiling(Number("memory") / 1073741824)),
            IsVirtual = values.GetValueOrDefault("virtual") == "1",
        };

        double Number(string key) => long.TryParse(values.GetValueOrDefault(key), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
    }

    private static long? Positive(double value) => value > 0 ? (long)value : null;
}
