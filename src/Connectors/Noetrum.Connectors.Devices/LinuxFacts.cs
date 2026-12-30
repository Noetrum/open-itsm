using System.Globalization;
using System.Net;

namespace Noetrum.Connectors.Devices;

/// <summary>What a Linux host is asked, and how its answer is read.</summary>
internal static class LinuxFacts
{
    /// <summary>
    /// Only reads, and prints one <c>key=value</c> per line. Nothing from the configuration or the host goes into it. Everything but the
    /// serial number can be read by any user. For a POSIX shell.
    /// </summary>
    public const string Script = """
        LC_ALL=C; PATH=/usr/sbin:/usr/bin:/sbin:/bin; export LC_ALL PATH
        first() { if [ -r "$2" ]; then echo "$1=$(tr -d "\000" < "$2" | head -n 1)"; fi; }
        echo "kernel=$(uname -s)"
        echo "host=$(hostname -f 2>/dev/null || uname -n)"
        for f in /etc/os-release /usr/lib/os-release; do if [ -r $f ]; then sed -n "s/^\(NAME\|VERSION_ID\)=/os.\1=/p" $f; break; fi; done
        first machine /etc/machine-id
        first vendor /sys/class/dmi/id/sys_vendor
        first product /sys/class/dmi/id/product_name
        first chassis /sys/class/dmi/id/chassis_type
        first serial /sys/class/dmi/id/product_serial
        first model /proc/device-tree/model
        first serial /proc/device-tree/serial-number
        echo "virt=$(systemd-detect-virt --vm 2>/dev/null)"
        echo "cores=$(lscpu -p=CORE,SOCKET 2>/dev/null | grep -v "^#" | sort -u | wc -l)"
        echo "threads=$(getconf _NPROCESSORS_ONLN 2>/dev/null)"
        echo "memory=$(sed -n "s/^MemTotal: *\([0-9]*\) kB/\1/p" /proc/meminfo)"
        lsblk -bdnr -o NAME,TYPE,RM,SIZE 2>/dev/null | sed "s/^/disk=/"
        ip -o addr show 2>/dev/null | while read -r n dev family address rest; do echo "address=$dev $address"; done
        for d in /sys/class/net/*; do if [ -r $d/address ]; then echo "mac=${d##*/} $(cat $d/address)"; fi; done
        ip -o route show default 2>/dev/null | sed -n "s/.* dev \([^ ]*\).*/route=\1/p"
        """;

    /// <summary>The one command that needs root, for the administrator to allow in sudoers.</summary>
    private const string SudoSerial = "\necho \"serial=$(sudo -n /usr/bin/cat /sys/class/dmi/id/product_serial 2>/dev/null)\"";

    /// <summary>DMI's numbers for desktops, laptops, tablets and other computers that people sit at.</summary>
    private static readonly HashSet<string> PersonalChassis = new(StringComparer.Ordinal)
    {
        "3", "4", "5", "6", "7", "8", "9", "10", "11", "12", "13", "14", "15", "16", "30", "31", "32", "35", "36",
    };

    private static readonly string[] VirtualProducts = ["virtual", "vmware", "kvm", "qemu", "xen", "openstack", "google compute engine", "amazon ec2", "bochs", "hvm domu"];

    /// <summary>In a shell of its own, since the user's may not be a POSIX one.</summary>
    public static string Command(bool useSudo) => $"sh -c '{(useSudo ? Script + SudoSerial : Script).ReplaceLineEndings("\n").Replace("'", "'\\''", StringComparison.Ordinal)}'";

    /// <param name="scanned">The address the host was reached at, to find its interface.</param>
    /// <returns>Null when it isn't Linux, or didn't run the script, such as a switch with its own command line.</returns>
    public static Finding? Read(string output, IPAddress scanned)
    {
        var lines = output.Split('\n').Select(l => l.Split('=', 2)).Where(l => l.Length == 2)
            .Select(l => (Key: l[0].Trim(), Value: l[1].Trim())).Where(l => l.Value.Length > 0).ToLookup(l => l.Key, l => l.Value, StringComparer.Ordinal);
        if (lines["kernel"].FirstOrDefault() != "Linux")
        {
            return null;
        }

        var vendor = lines["vendor"].FirstOrDefault();
        var product = lines["product"].FirstOrDefault() ?? lines["model"].FirstOrDefault();
        var isVirtual = lines["virt"].FirstOrDefault() switch
        {
            null => VirtualProducts.Any(v => $"{vendor} {product}".Contains(v, StringComparison.OrdinalIgnoreCase)),
            "none" => false,
            _ => true,
        };
        return new Finding
        {
            Kind = !isVirtual && lines["chassis"].Any(PersonalChassis.Contains) ? DeviceKind.Computer : DeviceKind.Server,
            SerialNumber = lines["serial"].LastOrDefault(),
            MachineId = lines["machine"].FirstOrDefault(),
            MacAddress = Mac(lines, scanned),
            HostName = lines["host"].FirstOrDefault(),
            Manufacturer = vendor,
            Model = product,
            OperatingSystem = Unquote(lines["os.NAME"].FirstOrDefault()) ?? "Linux",
            OsVersion = Unquote(lines["os.VERSION_ID"].FirstOrDefault()),

            // lsblk counts bytes, and disks are sold by the billion of them.
            DiskGb = Positive((long)Math.Round(lines["disk"].Sum(DiskBytes) / 1e9)),
            CpuCores = Positive(Number(lines["cores"].FirstOrDefault())) ?? Positive(Number(lines["threads"].FirstOrDefault())),

            // The kernel keeps some for itself, so the total is just below what's installed.
            MemoryGb = Positive((long)Math.Ceiling(Number(lines["memory"].FirstOrDefault()) / 1048576.0)),
            IsVirtual = isVirtual,
        };
    }

    private static string? Mac(ILookup<string, string> lines, IPAddress scanned)
    {
        // Behind address translation the host doesn't know the address it was reached at.
        var device = lines["address"].Select(a => a.Split(' ')).FirstOrDefault(a => a.Length == 2 && IPAddress.TryParse(a[1].Split('/')[0], out var own) && own.Equals(scanned))?[0]
            ?? lines["route"].FirstOrDefault();
        return lines["mac"].Select(m => m.Split(' ')).FirstOrDefault(m => m.Length == 2 && m[0] == device && m[1].Length == 17 && m[1] != "00:00:00:00:00:00")?[1];
    }

    /// <summary>Of fixed disks only, as <c>NAME TYPE RM SIZE</c>. zram is memory.</summary>
    private static double DiskBytes(string line) => line.Split(' ') is [var name, "disk", "0", var size] && !name.StartsWith("zram", StringComparison.Ordinal) ? Number(size) : 0;

    private static long Number(string? value) => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static long? Positive(long value) => value > 0 ? value : null;

    private static string? Unquote(string? value) => value?.Trim('"', '\'') is { Length: > 0 } text ? text : null;
}
