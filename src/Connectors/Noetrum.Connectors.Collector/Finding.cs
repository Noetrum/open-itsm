namespace Noetrum.Connectors.Collector;

internal enum DeviceKind
{
    Other,
    Computer,
    Server,
    NetworkDevice,
    Printer,
}

/// <summary>What one protocol, or several together, learned from an address. Null is unknown.</summary>
internal sealed record Finding
{
    public DeviceKind? Kind { get; init; }

    public string? SerialNumber { get; init; }

    /// <summary>The operating system's or firmware's own id for the machine. Only a hash of it leaves the collector.</summary>
    public string? MachineId { get; init; }

    public string? MacAddress { get; init; }

    public string? HostName { get; init; }

    public string? Manufacturer { get; init; }

    public string? Model { get; init; }

    public string? OperatingSystem { get; init; }

    public string? OsVersion { get; init; }

    public string? FirmwareVersion { get; init; }

    public string? NetworkRole { get; init; }

    public long? DiskGb { get; init; }

    public long? CpuCores { get; init; }

    public long? MemoryGb { get; init; }

    public bool? IsVirtual { get; init; }

    /// <summary>This, with the gaps filled in from a source that knows less well.</summary>
    public Finding Or(Finding? other) => other is null ? this : new Finding
    {
        Kind = Kind ?? other.Kind,
        SerialNumber = SerialNumber ?? other.SerialNumber,
        MachineId = MachineId ?? other.MachineId,
        MacAddress = MacAddress ?? other.MacAddress,
        HostName = HostName ?? other.HostName,
        Manufacturer = Manufacturer ?? other.Manufacturer,
        Model = Model ?? other.Model,
        OperatingSystem = OperatingSystem ?? other.OperatingSystem,

        // A version belongs to the system it was read with.
        OsVersion = OperatingSystem is null ? other.OsVersion : OsVersion,
        FirmwareVersion = FirmwareVersion ?? other.FirmwareVersion,
        NetworkRole = NetworkRole ?? other.NetworkRole,
        DiskGb = DiskGb ?? other.DiskGb,
        CpuCores = CpuCores ?? other.CpuCores,
        MemoryGb = MemoryGb ?? other.MemoryGb,
        IsVirtual = IsVirtual ?? other.IsVirtual,
    };
}

/// <summary>Reads devices over one protocol.</summary>
internal interface IDeviceProbe
{
    /// <summary>How well it knows a device: findings of a lower rank win.</summary>
    int Rank { get; }

    /// <summary>What's at the address, or null when nothing answers or lets the collector in.</summary>
    Task<Finding?> ReadAsync(System.Net.IPAddress address, CancellationToken cancellationToken);
}
