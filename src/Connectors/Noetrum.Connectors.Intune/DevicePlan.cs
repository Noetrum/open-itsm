using System.Text.Json.Nodes;
using Noetrum.Client.Models;
using ItemFields = System.Text.Json.Nodes.JsonObject;

namespace Noetrum.Connectors.Intune;

/// <summary>What one run sends to Noetrum.</summary>
/// <param name="Items">Every device in scope, as a configuration item.</param>
/// <param name="Missing">External ids of items synced earlier whose device is gone or out of scope.</param>
/// <param name="Unknown">Devices left alone because Intune doesn't say what they run, so their type can't be told.</param>
/// <param name="Repeated">Older enrolments of a device that is in Intune more than once.</param>
internal sealed record DevicePlan(IReadOnlyList<CiBatchUpsertEntry> Items, IReadOnlyList<string> Missing, int Unknown, int Repeated)
{
    private const string UsedBy = "used_by";
    private const int NameMaxLength = 200;

    /// <summary>What makers leave in the serial number when they don't set one, in lower case without spaces and punctuation.</summary>
    private static readonly HashSet<string> Placeholders = new(StringComparer.Ordinal)
    {
        "defaultstring", "tobefilledbyoem", "systemserialnumber", "notspecified", "notapplicable", "notavailable", "none", "unknown", "invalid", "na", "oem", "123456789", "0123456789",
    };

    /// <param name="known">External ids of the items this connector synced earlier that aren't recorded as missing.</param>
    public static DevicePlan Create(IReadOnlyList<IntuneDevice> devices, IntuneOptions options, IReadOnlyCollection<string> known)
    {
        // Only a device that is known to be the company's, unless personal ones are wanted too.
        var inScope = devices.Where(d => options.IncludePersonal || Is(d.ManagedDeviceOwnerType, "company")).ToList();

        // The same maker, model and serial number is one device, enrolled more than once. With another maker or model
        // the number isn't unique after all, and those devices go by Intune's id.
        var shared = inScope.Where(d => Serial(d) is not null).GroupBy(d => Serial(d)!, StringComparer.Ordinal)
            .Where(g => g.Select(d => (Clean(d.Manufacturer, 100)?.ToUpperInvariant(), Clean(d.Model, 100)?.ToUpperInvariant())).Distinct().Count() > 1)
            .Select(g => g.Key).ToHashSet(StringComparer.Ordinal);

        var latest = inScope
            .GroupBy(d => ExternalId(d, shared), StringComparer.Ordinal)
            .Select(g => (Id: g.Key, Device: g.OrderByDescending(d => d.LastSyncDateTime).ThenBy(d => d.Id, StringComparer.Ordinal).First()))
            .OrderBy(d => d.Id, StringComparer.Ordinal)
            .ToList();

        var items = latest.Select(d => (d.Id, d.Device, Type: TypeOf(d.Device, options))).ToList();
        var present = latest.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        return new DevicePlan(
            [.. items.Where(i => i.Type is not null).Select(i => ToEntry(i.Id, i.Device, i.Type!, isMobile: i.Type == options.MobileType && IsMobile(i.Device)))],
            [.. known.Where(id => !present.Contains(id))],
            items.Count(i => i.Type is null),
            inScope.Count - latest.Count);
    }

    /// <summary>The serial number where there is a usable one: Intune's id changes when a device is wiped and enrolled again.</summary>
    private static string ExternalId(IntuneDevice device, HashSet<string> shared) =>
        Serial(device) is { } serial && !shared.Contains(serial) ? $"serial:{Uri.EscapeDataString(serial)}" : $"device:{device.Id}";

    private static string? Serial(IntuneDevice device)
    {
        var serial = Clean(device.SerialNumber, 50)?.ToUpperInvariant();
        var letters = new string([.. (serial ?? string.Empty).Where(char.IsLetterOrDigit)]).ToLowerInvariant();
        return letters.Length < 4 || letters.Distinct().Count() == 1 || Placeholders.Contains(letters) ? null : serial;
    }

    private static CiBatchUpsertEntry ToEntry(string externalId, IntuneDevice device, string type, bool isMobile)
    {
        // Merged into the item, so only what Intune knows is sent: a blank here must not clear what a person filled in.
        var fields = new ItemFields();
        void Set(string key, JsonNode? value)
        {
            if (value is not null)
            {
                fields[key] = value;
            }
        }

        Set("serial_number", Serial(device));
        Set("manufacturer", Clean(device.Manufacturer, 100));
        Set("model", Clean(device.Model, 100));
        Set("operating_system", Clean(device.OperatingSystem, 100));
        Set("os_version", Clean(device.OsVersion, 50));
        Set("mac_address", MacAddress(device.WiFiMacAddress));
        Set("disk_gb", device.TotalStorageSpaceInBytes is > 0 and var bytes ? (long)Math.Round(bytes / 1e9) : null);
        if (isMobile)
        {
            Set("imei", Imei(device.Imei));

            // Intune hides most of the number on some devices.
            Set("phone_number", Clean(device.PhoneNumber, 32) is { } number && !number.Contains('*', StringComparison.Ordinal) ? number : null);
        }

        // Who uses it is Intune's to say, including that nobody in particular does.
        var user = Guid.TryParse(device.UserId, out var id) && id != Guid.Empty ? id.ToString("D") : null;
        return new CiBatchUpsertEntry
        {
            ExternalId = externalId,
            Item = new CreateConfigurationItemRequest
            {
                TypeKey = type,
                Name = Clean(device.DeviceName, NameMaxLength) ?? Clean($"{device.Model} {Serial(device)}", NameMaxLength) ?? $"Device {device.Id}",
                Ext = new Client.Models.JsonObject(fields),
            },
            People = new CiBatchUpsertEntry_people { AdditionalData = new Dictionary<string, object> { [UsedBy] = user! } },
        };
    }

    private static string? TypeOf(IntuneDevice device, IntuneOptions options)
    {
        var system = device.OperatingSystem?.Trim();
        return string.IsNullOrEmpty(system) || Is(system, "unknown") ? null : IsMobile(device) ? options.MobileType : options.ComputerType;
    }

    private static bool IsMobile(IntuneDevice device) =>
        device.OperatingSystem?.Trim() is { } system
        && (system.StartsWith("ios", StringComparison.OrdinalIgnoreCase) || system.StartsWith("ipad", StringComparison.OrdinalIgnoreCase)
            || system.StartsWith("android", StringComparison.OrdinalIgnoreCase) || system.StartsWith("windows phone", StringComparison.OrdinalIgnoreCase));

    private static bool Is(string? value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);

    /// <summary>As people write them, <c>AA:BB:CC:DD:EE:FF</c>, so identification rules can match. Intune leaves out the colons.</summary>
    private static string? MacAddress(string? value)
    {
        var digits = new string([.. (value ?? string.Empty).Where(char.IsAsciiHexDigit)]).ToUpperInvariant();
        return digits.Length == 12 && digits.Any(c => c != '0') ? string.Join(':', digits.Chunk(2).Select(c => new string(c))) : null;
    }

    private static string? Imei(string? value)
    {
        var digits = new string([.. (value ?? string.Empty).Where(char.IsAsciiDigit)]);
        return digits.Length is >= 14 and <= 17 ? digits : null;
    }

    private static string? Clean(string? value, int maxLength)
    {
        var text = new string([.. (value ?? string.Empty).Where(c => !char.IsControl(c))]).Trim();
        return text.Length == 0 ? null : text.Length <= maxLength ? text : text[..maxLength].TrimEnd();
    }
}
