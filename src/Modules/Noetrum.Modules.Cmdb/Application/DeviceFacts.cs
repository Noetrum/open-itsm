using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>
/// Turns what a device says about itself into field values. Devices report plenty that isn't true: values that identify nothing are
/// dropped, since identification rules would take every device sharing one for the same item. Malformed ones are errors.
/// </summary>
internal static class DeviceFacts
{
    /// <summary>What makers leave in the serial number when they don't set one, in lower case without spaces and punctuation.</summary>
    private static readonly HashSet<string> Placeholders = new(StringComparer.Ordinal)
    {
        "defaultstring", "tobefilledbyoem", "systemserialnumber", "chassisserialnumber", "baseboardserialnumber", "serialnumber", "notspecified",
        "notapplicable", "notavailable", "notsettable", "none", "null", "unknown", "invalid", "empty", "na", "oem", "123456789", "0123456789", "1234567890",
    };

    public static (JsonObject Fields, Dictionary<string, string[]> Errors) Read(DiscoveredDevice device)
    {
        var fields = new JsonObject();
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        void Text(string key, string? value, int maxLength)
        {
            if (Clean(value, maxLength) is { } text)
            {
                fields[key] = text;
            }
        }

        void Count(string key, string name, long? value)
        {
            if (value is < 0 or > int.MaxValue)
            {
                errors[name] = [$"Must be between 0 and {int.MaxValue}."];
            }
            else if (value is > 0)
            {
                fields[key] = value;
            }
        }

        Text("serial_number", Serial(device.SerialNumber), 100);
        Text("manufacturer", device.Manufacturer, 100);
        Text("model", device.Model, 100);
        Text("host_name", device.HostName, 255);
        Text("operating_system", device.OperatingSystem, 100);
        Text("os_version", device.OsVersion, 50);
        Text("hypervisor", device.Hypervisor, 100);
        Text("network_role", device.NetworkRole, 100);
        Text("firmware_version", device.FirmwareVersion, 50);
        Count("disk_gb", "diskGb", device.DiskGb);
        Count("cpu_count", "cpuCores", device.CpuCores);
        Count("memory_gb", "memoryGb", device.MemoryGb);
        if (device.IsVirtual is { } isVirtual)
        {
            fields["is_virtual"] = isVirtual;
        }

        if (!TryReadIp(device.IpAddress, out var ip))
        {
            errors["ipAddress"] = ["Must be an IPv4 or IPv6 address."];
        }
        else
        {
            Text("ip_address", ip, 45);
        }

        if (!TryReadMac(device.MacAddress, out var mac))
        {
            errors["macAddress"] = ["Must be a MAC address of 12 hexadecimal digits."];
        }
        else
        {
            Text("mac_address", mac, 17);
        }

        return (fields, errors);
    }

    /// <summary>Without control characters and surrounding spaces, cut to the field's length; null when nothing is left.</summary>
    internal static string? Clean(string? value, int maxLength)
    {
        var text = new string([.. (value ?? string.Empty).Where(c => !char.IsControl(c))]).Trim();
        if (text.Length > maxLength)
        {
            // Not through the middle of a surrogate pair, which the database would refuse.
            text = text[..(char.IsHighSurrogate(text[maxLength - 1]) ? maxLength - 1 : maxLength)].TrimEnd();
        }

        return text.Length == 0 ? null : text;
    }

    private static string? Serial(string? value)
    {
        // One that has to be cut could become the same as another device's.
        var serial = Clean(value, int.MaxValue)?.ToUpperInvariant();
        var letters = new string([.. (serial ?? string.Empty).Where(char.IsLetterOrDigit)]).ToLowerInvariant();
        return serial is null || serial.Length > 100 || letters.Length < 4 || letters.Distinct().Count() == 1 || Placeholders.Contains(letters) ? null : serial;
    }

    private static bool TryReadIp(string? value, out string? address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        // "10" and "10.1" are addresses to IPAddress, but not to anyone else.
        var text = value.Trim();
        if (!IPAddress.TryParse(text, out var ip) || (ip.AddressFamily == AddressFamily.InterNetwork && text.Count(c => c == '.') != 3))
        {
            return false;
        }

        // Rebuilt from its bytes, without the zone, which means something only on the device.
        ip = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : new IPAddress(ip.GetAddressBytes());
        var bytes = ip.GetAddressBytes();
        var isLocal = IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || (bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254);
        address = isLocal ? null : ip.ToString();
        return true;
    }

    /// <summary>As people write them, <c>AA:BB:CC:DD:EE:FF</c>, so identification rules can match.</summary>
    private static bool TryReadMac(string? value, out string? address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var digits = new string([.. value.Trim().Where(c => c is not (':' or '-' or '.'))]).ToUpperInvariant();
        if (digits.Length != 12 || !digits.All(char.IsAsciiHexDigit))
        {
            return false;
        }

        address = digits is "000000000000" or "FFFFFFFFFFFF" ? null : string.Join(':', digits.Chunk(2).Select(c => new string(c)));
        return true;
    }
}
