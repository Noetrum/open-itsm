using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Collector;

/// <summary>What the probes need from the network besides their own protocol.</summary>
internal sealed partial class NetworkTools(IOptions<ScanOptions> scan, ILogger<NetworkTools> logger)
{
    /// <summary>Whether something accepts connections on the port, found out quickly: most addresses of a network have nothing there.</summary>
    public async Task<bool> IsOpenAsync(IPAddress address, int port, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(scan.Value.ConnectTimeout);
        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, port), timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            LogClosed(logger, address, port);
            return false;
        }
    }

    /// <summary>The address's name in DNS.</summary>
    public async Task<string?> FindNameAsync(IPAddress address, CancellationToken cancellationToken)
    {
        try
        {
            // Asking the resolver can't be cancelled on every platform, so the wait is.
            var name = (await Dns.GetHostEntryAsync(address.ToString(), cancellationToken).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken)).HostName.TrimEnd('.');
            return Uri.CheckHostName(name) == UriHostNameType.Dns ? name : null;
        }
        catch (Exception ex) when (ex is SocketException or System.TimeoutException)
        {
            LogNoName(logger, address);
            return null;
        }
    }

    [LoggerMessage(EventId = 331, Level = LogLevel.Trace, Message = "{Address} doesn't accept connections on port {Port}")]
    private static partial void LogClosed(ILogger logger, IPAddress address, int port);

    [LoggerMessage(EventId = 332, Level = LogLevel.Debug, Message = "{Address} has no name in DNS")]
    private static partial void LogNoName(ILogger logger, IPAddress address);
}
