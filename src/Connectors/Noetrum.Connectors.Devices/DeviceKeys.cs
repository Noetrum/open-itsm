using System.Security.Cryptography;
using System.Text;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Devices;

/// <summary>What identifies a device, best first. An IP address isn't among them: tomorrow it can be another device's.</summary>
internal sealed record DeviceKeys(string? Serial, string? Machine, string? Mac)
{
    /// <summary>MAC addresses that routers and load balancers share or take over (VRRP, HSRP, GLBP), and those VMware gives its own adapters on every host.</summary>
    private static readonly string[] SharedMacs = ["00005E", "00000C07AC", "00000C9FF", "0007B4", "005056C0"];

    public IReadOnlyList<string?> Ranked => [Serial, Machine, Mac];

    public IEnumerable<string> All => Ranked.OfType<string>();

    public static DeviceKeys Of(Finding finding) => new(
        SerialNumbers.Usable(finding.SerialNumber) is { } serial ? SerialKey(serial) : null,
        MachineKey(finding.MachineId),
        IsIdentifyingMac(finding.MacAddress) ? $"mac:{MacDigits(finding.MacAddress)}" : null);

    /// <summary>Assigned by a maker, or by KVM, which always uses the same locally administered prefix.</summary>
    public static bool IsIdentifyingMac(string? address)
    {
        var digits = MacDigits(address);
        return digits.Length == 12 && digits != "000000000000"
            && (digits.StartsWith("525400", StringComparison.Ordinal) || (Convert.ToByte(digits[..2], 16) & 0b11) == 0)
            && !SharedMacs.Any(s => digits.StartsWith(s, StringComparison.Ordinal));
    }

    /// <summary>Whether they disagree on a key that both have and that identifies better than <paramref name="rank"/>.</summary>
    public bool Contradicts(DeviceKeys other, int rank) =>
        Ranked.Take(rank).Zip(other.Ranked).Any(k => k.First is not null && k.Second is not null && k.First != k.Second);

    public DeviceKeys Without(IReadOnlySet<string> keys) => new(Keep(Serial, keys), Keep(Machine, keys), Keep(Mac, keys));

    public DeviceKeys Or(DeviceKeys other) => new(Serial ?? other.Serial, Machine ?? other.Machine, Mac ?? other.Mac);

    private static string? Keep(string? key, IReadOnlySet<string> without) => key is null || without.Contains(key) ? null : key;

    private static string MacDigits(string? value) => new string([.. (value ?? string.Empty).Where(char.IsAsciiHexDigit)]).ToUpperInvariant();

    /// <summary>Noetrum takes ids of up to 200 characters, and escaping can triple the length.</summary>
    private static string SerialKey(string serial) =>
        Uri.EscapeDataString(serial) is { Length: <= 190 } escaped ? $"serial:{escaped}" : $"serial:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(serial)))}";

    private static string? MachineKey(string? id)
    {
        var digits = new string([.. (id ?? string.Empty).Where(char.IsAsciiHexDigit)]).ToLowerInvariant();

        // The second is what several makers left in their firmware.
        if (digits.Length != 32 || digits.Distinct().Count() == 1 || digits == "03000200040005000006000700080009")
        {
            return null;
        }

        // systemd asks not to pass the id on as it is, since programs derive secrets from it.
        return $"machine:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"noetrum-collector:{digits}")))[..32]}";
    }
}
