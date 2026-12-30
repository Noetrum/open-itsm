namespace Noetrum.Connectors.Devices;

/// <summary>The configuration item type for each kind of device: <c>hardware</c>'s derived types. Kinds without one are skipped.</summary>
internal sealed class TypeOptions
{
    public const string SectionName = "Types";

    public string Computer { get; set; } = "computer";

    public string Server { get; set; } = "server";

    public string NetworkDevice { get; set; } = "network_device";

    /// <summary>Noetrum has no built-in type for printers.</summary>
    public string Printer { get; set; } = string.Empty;

    /// <summary>Devices that answer to SNMP but are none of the above, such as power supplies and cameras.</summary>
    public string Other { get; set; } = string.Empty;

    public string? For(DeviceKind kind)
    {
        var type = kind switch
        {
            DeviceKind.Computer => Computer,
            DeviceKind.Server => Server,
            DeviceKind.NetworkDevice => NetworkDevice,
            DeviceKind.Printer => Printer,
            _ => Other,
        };
        return string.IsNullOrWhiteSpace(type) ? null : type.Trim();
    }
}
