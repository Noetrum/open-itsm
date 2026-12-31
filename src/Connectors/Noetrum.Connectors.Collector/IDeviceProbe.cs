namespace Noetrum.Connectors.Collector;

/// <summary>Reads devices over one protocol.</summary>
internal interface IDeviceProbe
{
    /// <summary>How well it knows a device: findings of a lower rank win.</summary>
    int Rank { get; }

    /// <summary>What's at the address, or null when nothing answers or lets the collector in.</summary>
    Task<Finding?> ReadAsync(System.Net.IPAddress address, CancellationToken cancellationToken);
}
