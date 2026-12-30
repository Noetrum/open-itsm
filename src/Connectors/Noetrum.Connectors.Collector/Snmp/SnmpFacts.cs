using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Lextm.SharpSnmpLib;

namespace Noetrum.Connectors.Collector.Snmp;

/// <summary>Works out what a device is from the standard MIBs, which most makers fill in at least partly.</summary>
internal static partial class SnmpFacts
{
    private const string Description = "1.3.6.1.2.1.1.1.0";
    private const string ObjectId = "1.3.6.1.2.1.1.2.0";
    private const string Name = "1.3.6.1.2.1.1.5.0";
    private const string Forwarding = "1.3.6.1.2.1.4.1.0";
    private const string BridgeAddress = "1.3.6.1.2.1.17.1.1.0";
    private const string BridgePorts = "1.3.6.1.2.1.17.1.2.0";
    private const string PrinterSerial = "1.3.6.1.2.1.43.5.1.1.17.1";
    private const string DeviceDescription = "1.3.6.1.2.1.25.3.2.1.3.1";
    private const string InterfaceType = "1.3.6.1.2.1.2.2.1.3";
    private const string InterfaceAddress = "1.3.6.1.2.1.2.2.1.6";
    private const string Physical = "1.3.6.1.2.1.47.1.1.1.1";
    private const int Ethernet = 6;
    private const int Chassis = 3;
    private const int Stack = 11;

    /// <summary>Makers by the number their object ids start with.</summary>
    private static readonly Dictionary<string, string> Makers = new(StringComparer.Ordinal)
    {
        ["9"] = "Cisco",
        ["11"] = "HP",
        ["171"] = "D-Link",
        ["318"] = "APC",
        ["674"] = "Dell",
        ["890"] = "Zyxel",
        ["1588"] = "Brocade",
        ["1916"] = "Extreme Networks",
        ["1991"] = "Ruckus",
        ["2011"] = "Huawei",
        ["2636"] = "Juniper Networks",
        ["3375"] = "F5",
        ["4526"] = "Netgear",
        ["8741"] = "SonicWall",
        ["11863"] = "TP-Link",
        ["12356"] = "Fortinet",
        ["14823"] = "Aruba",
        ["14988"] = "MikroTik",
        ["25461"] = "Palo Alto Networks",
        ["29671"] = "Cisco Meraki",
        ["30065"] = "Arista Networks",
        ["41112"] = "Ubiquiti",
        ["47196"] = "HPE Aruba Networking",
    };

    private static readonly HashSet<string> FirewallMakers = new(StringComparer.Ordinal) { "8741", "12356", "25461" };

    public static async Task<Finding> ReadAsync(ISnmpAgent agent, CancellationToken cancellationToken)
    {
        var values = await agent.GetAsync([Description, ObjectId, Name, Forwarding, BridgeAddress, BridgePorts, PrinterSerial, DeviceDescription], cancellationToken);
        var description = Text(values, Description) ?? string.Empty;
        var maker = Maker(values);
        var (serial, model, manufacturer, firmware) = await ReadChassisAsync(agent, cancellationToken);
        var isPrinter = values.ContainsKey(PrinterSerial);
        var system = OperatingSystem(description);
        var role = system is null && !isPrinter ? NetworkRole(values, maker, description) : null;
        var kind = isPrinter ? DeviceKind.Printer
            : role is not null ? DeviceKind.NetworkDevice

            // SNMP says too little to tell a workstation from a server, and it's servers that have it turned on.
            : system is not null ? DeviceKind.Server
            : DeviceKind.Other;

        return new Finding
        {
            Kind = kind,
            SerialNumber = serial ?? Text(values, PrinterSerial),
            MacAddress = await ReadMacAsync(agent, values, cancellationToken),
            HostName = Text(values, Name),
            Manufacturer = manufacturer ?? (maker is not null ? Makers.GetValueOrDefault(maker) : null),
            Model = model ?? (isPrinter ? Text(values, DeviceDescription) : null),
            OperatingSystem = system,
            FirmwareVersion = kind == DeviceKind.NetworkDevice ? firmware ?? VersionIn(description) : null,
            NetworkRole = role,
        };
    }

    /// <summary>What the device says about its housing; for a stack of switches, about the first of them.</summary>
    private static async Task<(string? Serial, string? Model, string? Manufacturer, string? Firmware)> ReadChassisAsync(ISnmpAgent agent, CancellationToken cancellationToken)
    {
        var classes = await agent.GetColumnAsync($"{Physical}.5", cancellationToken);
        var chassis = classes.Where(c => Number(c.Value) is Chassis or Stack && c.Key.All(char.IsAsciiDigit))
            .OrderBy(c => Number(c.Value)).ThenBy(c => int.Parse(c.Key, CultureInfo.InvariantCulture)).Select(c => c.Key).Take(3).ToList();
        foreach (var row in chassis)
        {
            string Column(int column) => $"{Physical}.{column.ToString(CultureInfo.InvariantCulture)}.{row}";
            var entity = await agent.GetAsync([Column(9), Column(10), Column(11), Column(12), Column(13)], cancellationToken);
            if (Text(entity, Column(11)) is { } serial)
            {
                return (serial, Text(entity, Column(13)), Text(entity, Column(12)), Text(entity, Column(10)) ?? Text(entity, Column(9)));
            }
        }

        return default;
    }

    /// <summary>The bridge's own address, or else the lowest of the built-in interfaces: the same one whichever address was scanned.</summary>
    private static async Task<string?> ReadMacAsync(ISnmpAgent agent, IReadOnlyDictionary<string, ISnmpData> values, CancellationToken cancellationToken)
    {
        if (values.TryGetValue(BridgeAddress, out var bridge) && Mac(bridge) is { } address && DeviceKeys.IsIdentifyingMac(address))
        {
            return address;
        }

        var types = await agent.GetColumnAsync(InterfaceType, cancellationToken);
        var addresses = await agent.GetColumnAsync(InterfaceAddress, cancellationToken);
        return addresses.Where(a => types.TryGetValue(a.Key, out var type) && Number(type) == Ethernet)
            .Select(a => Mac(a.Value)).Where(DeviceKeys.IsIdentifyingMac).Order(StringComparer.Ordinal).FirstOrDefault();
    }

    private static string? NetworkRole(IReadOnlyDictionary<string, ISnmpData> values, string? maker, string description)
    {
        var ports = values.TryGetValue(BridgePorts, out var count) ? Number(count) : 0;
        var forwards = values.TryGetValue(Forwarding, out var forwarding) && Number(forwarding) == 1;
        return maker is not null && FirewallMakers.Contains(maker) || description.Contains("firewall", StringComparison.OrdinalIgnoreCase) || description.Contains("Adaptive Security Appliance", StringComparison.OrdinalIgnoreCase) ? "firewall"
            : maker == "3375" ? "load_balancer"
            : AccessPoint().IsMatch(description) ? "wireless_access_point"
            : ports > 0 ? "switch"
            : forwards ? "router"
            : null;
    }

    private static string? OperatingSystem(string description) =>
        description.StartsWith("Linux ", StringComparison.Ordinal) ? "Linux"
        : description.Contains("Software: Windows", StringComparison.Ordinal) ? "Windows"
        : description.StartsWith("FreeBSD ", StringComparison.Ordinal) ? "FreeBSD"
        : description.StartsWith("VMware ESX", StringComparison.Ordinal) ? "VMware ESXi"
        : null;

    /// <summary>The number after <c>1.3.6.1.4.1</c>.</summary>
    private static string? Maker(IReadOnlyDictionary<string, ISnmpData> values)
    {
        const string enterprises = "1.3.6.1.4.1.";
        return values.TryGetValue(ObjectId, out var id) && id.ToString() is { } text && text.TrimStart('.') is var number && number.StartsWith(enterprises, StringComparison.Ordinal)
            ? number[enterprises.Length..].Split('.')[0]
            : null;
    }

    private static string? VersionIn(string description) => Version().Match(description) is { Success: true } match ? match.Groups[1].Value.TrimEnd(',', '.') : null;

    private static string? Text(IReadOnlyDictionary<string, ISnmpData> values, string id)
    {
        if (!values.TryGetValue(id, out var value) || value is not OctetString octets)
        {
            return null;
        }

        var text = Encoding.UTF8.GetString(octets.GetRaw()).Trim('\0', ' ', '\r', '\n', '\t');
        return text.Length == 0 ? null : text;
    }

    private static long Number(ISnmpData value) => long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static string? Mac(ISnmpData value) => value is OctetString octets && octets.GetRaw() is { Length: 6 } bytes ? string.Join(':', bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture))) : null;

    [GeneratedRegex(@"\bVersion:?\s+v?([0-9][^\s,;]{0,40})", RegexOptions.IgnoreCase)]
    private static partial Regex Version();

    [GeneratedRegex(@"\baccess point\b|\bUAP\b|\bAironet\b", RegexOptions.IgnoreCase)]
    private static partial Regex AccessPoint();
}
