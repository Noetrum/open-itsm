using Microsoft.Extensions.Options;
using Noetrum.Client.Models;
using Noetrum.Connectors.Core;
using Noetrum.Connectors.Devices;

namespace Noetrum.Connectors.Jamf;

/// <summary>The Macs, iPhones, iPads and Apple TVs that Jamf Pro manages, except those enrolled as a person's own.</summary>
internal sealed class JamfInventory(JamfClient jamf, IOptions<JamfOptions> options) : IInventory
{
    internal const string ComputersPath = "api/v4/computers-inventory?section=GENERAL&section=HARDWARE&section=OPERATING_SYSTEM&section=STORAGE";
    internal const string MobileDevicesPath = "api/v2/mobile-devices/detail?section=GENERAL&section=HARDWARE&sort=mobileDeviceId:asc";

    private const string SharedApplications = "/Applications/";

    public async Task<Inventory> ReadAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var computers = await jamf.ReadAsync<JamfComputer>($"{ComputersPath}{(settings.ReadSoftware ? "&section=APPLICATIONS" : string.Empty)}&sort=id:asc", c => c.Id, cancellationToken);
        var mobiles = settings.IncludeMobileDevices ? await jamf.ReadAsync<JamfMobileDevice>(MobileDevicesPath, m => m.MobileDeviceId, cancellationToken) : [];
        return Read(computers, mobiles, settings);
    }

    internal static Inventory Read(IEnumerable<JamfComputer> computers, IEnumerable<JamfMobileDevice> mobiles, JamfOptions settings)
    {
        var devices = new List<DiscoveredDevice>();
        var software = new Dictionary<string, IReadOnlyList<SoftwareEntry>>(StringComparer.Ordinal);

        var managedComputers = computers.Where(c => IsManaged(c.General?.RemoteManagement?.Managed, c.Id) && !IsPersonal(c.General?.AppleEnrollmentType, null));
        foreach (var (externalId, computer) in Latest(managedComputers, c => c.Hardware?.SerialNumber, c => c.Id, "computer"))
        {
            devices.Add(ToDevice(externalId, computer, settings.ComputerType));

            // Every Mac has applications, so none means that Jamf doesn't collect them.
            if (settings.ReadSoftware && computer.Applications is { Count: > 0 } applications)
            {
                software[externalId] = SoftwareFacts.Distinct(applications.Where(a => a.Path?.StartsWith(SharedApplications, StringComparison.Ordinal) == true).Select(ToSoftware));
            }
        }

        var managedMobiles = mobiles.Where(m => IsManaged(m.General?.Managed, m.MobileDeviceId) && !IsPersonal(m.General?.AppleEnrollmentType, m.General?.DeviceOwnershipType));
        foreach (var (externalId, mobile) in Latest(managedMobiles, m => m.Hardware?.SerialNumber, m => m.MobileDeviceId, "mobile"))
        {
            devices.Add(ToDevice(externalId, mobile, settings.MobileType));
        }

        return new Inventory(devices, software);
    }

    private static DiscoveredDevice ToDevice(string externalId, JamfComputer computer, string type)
    {
        var (general, hardware) = (computer.General, computer.Hardware);
        var serial = Serial(hardware?.SerialNumber);
        return new DiscoveredDevice
        {
            ExternalId = externalId,
            TypeKey = type,
            Name = Known(general?.Name) ?? serial ?? $"Mac {computer.Id}",
            SerialNumber = serial,
            Manufacturer = Known(hardware?.Make) ?? "Apple",
            Model = Known(hardware?.Model) ?? Known(hardware?.ModelIdentifier),
            OperatingSystem = Known(computer.OperatingSystem?.Name),
            OsVersion = Known(computer.OperatingSystem?.Version),
            IpAddress = Known(general?.LastReportedIpV4),
            MacAddress = MacAddress(hardware),
            CpuCores = Positive(hardware?.CoreCount),
            MemoryGb = Positive((long)Math.Round((hardware?.TotalRamMegabytes ?? 0) / 1024.0)),

            // The other disks can be external ones and disk images.
            DiskGb = Positive((long)Math.Round((computer.Storage?.Disks?.FirstOrDefault(d => d.Partitions?.Any(p => p.PartitionType == "BOOT") == true)?.SizeMegabytes ?? 0) / 1000.0)),
            IsVirtual = hardware?.ModelIdentifier?.StartsWith("VirtualMac", StringComparison.Ordinal) == true ? true : null,
        };
    }

    private static DiscoveredDevice ToDevice(string externalId, JamfMobileDevice mobile, string type)
    {
        var (general, hardware) = (mobile.General, mobile.Hardware);
        var serial = Serial(hardware?.SerialNumber);
        var model = Known(hardware?.Model) ?? Known(hardware?.ModelIdentifier);
        return new DiscoveredDevice
        {
            ExternalId = externalId,
            TypeKey = type,
            Name = Known(general?.DisplayName) ?? serial ?? $"{model ?? "Device"} {mobile.MobileDeviceId}",
            SerialNumber = serial,
            Manufacturer = "Apple",
            Model = model,

            // Jamf calls iPads iOS too.
            OperatingSystem = mobile.DeviceType == "iOS" && model?.StartsWith("iPad", StringComparison.Ordinal) == true ? "iPadOS" : Known(mobile.DeviceType),
            OsVersion = Known(general?.OsVersion),

            // Its IP address is left out: Jamf doesn't say if that's the device's own or that of the network it's behind.
            MacAddress = Known(hardware?.WifiMacAddress),
        };
    }

    /// <summary>A device by its serial number, which stays when it's deleted from Jamf and enrolled again. Of records with the same one, the newest counts.</summary>
    private static IEnumerable<(string ExternalId, T Record)> Latest<T>(IEnumerable<T> records, Func<T, string?> serial, Func<T, string> id, string kind) =>
        records.GroupBy(r => Serial(serial(r)) is { } known ? $"serial:{Uri.EscapeDataString(known)}" : $"jamf:{kind}:{id(r)}", StringComparer.Ordinal)
            .Select(g => (g.Key, g.OrderByDescending(r => id(r).Length).ThenByDescending(id, StringComparer.Ordinal).First()));

    /// <summary>Skipping a device without an answer would report it as gone.</summary>
    private static bool IsManaged(bool? managed, string id) => managed ?? throw new InvalidDataException($"Jamf Pro doesn't say whether device {id} is managed.");

    private static bool IsPersonal(string? enrollmentType, string? ownership) => enrollmentType == "user" || ownership is "UserEnrollment" or "AccountDrivenUserEnrollment";

    /// <summary>Wi-Fi is built in, while a network cable can be in an adapter or dock that several Macs share.</summary>
    private static string? MacAddress(JamfHardware? hardware) =>
        Known(hardware?.AltNetworkAdapterType == "IEEE80211" ? hardware.AltMacAddress : null) ?? Known(hardware?.MacAddress);

    private static SoftwareEntry? ToSoftware(JamfApplication application) => SoftwareFacts.Create(
        application.Name?.EndsWith(".app", StringComparison.OrdinalIgnoreCase) == true ? application.Name[..^4] : application.Name,
        Known(application.CfBundleShortVersionString) ?? application.Version, null);

    private static string? Serial(string? value) => SerialNumbers.Usable(Known(value));

    private static long? Positive(long? value) => value > 0 ? value : null;

    private static string? Known(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal sealed record JamfComputer(
    string Id, JamfComputerGeneral? General = null, JamfHardware? Hardware = null, JamfOperatingSystem? OperatingSystem = null, JamfStorage? Storage = null,
    IReadOnlyList<JamfApplication>? Applications = null);

internal sealed record JamfComputerGeneral(string? Name, string? LastReportedIpV4, string? AppleEnrollmentType, JamfRemoteManagement? RemoteManagement);

internal sealed record JamfRemoteManagement(bool? Managed);

internal sealed record JamfHardware(
    string? Make, string? Model, string? ModelIdentifier, string? SerialNumber, long? CoreCount, long? TotalRamMegabytes,
    string? MacAddress, string? AltNetworkAdapterType, string? AltMacAddress);

internal sealed record JamfOperatingSystem(string? Name, string? Version);

internal sealed record JamfStorage(IReadOnlyList<JamfDisk>? Disks);

internal sealed record JamfDisk(long? SizeMegabytes, IReadOnlyList<JamfPartition>? Partitions);

internal sealed record JamfPartition(string? PartitionType);

internal sealed record JamfApplication(string? Name, string? Path, string? Version, string? CfBundleShortVersionString);

internal sealed record JamfMobileDevice(string MobileDeviceId, string? DeviceType, JamfMobileGeneral? General = null, JamfMobileHardware? Hardware = null);

internal sealed record JamfMobileGeneral(string? DisplayName, string? OsVersion, bool? Managed, string? DeviceOwnershipType, string? AppleEnrollmentType);

internal sealed record JamfMobileHardware(string? Model, string? ModelIdentifier, string? SerialNumber, string? WifiMacAddress);
