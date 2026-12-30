using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Collector.WinRm;

/// <summary>Reads Windows computers over WinRM, but only signs in to those whose certificate this machine trusts.</summary>
internal sealed partial class WinRmProbe : IDeviceProbe
{
    private const int MaxAnswer = 4 * 1024 * 1024;

    private readonly NetworkTools _network;
    private readonly PasswordGuard _guard;
    private readonly WinRmOptions _options;
    private readonly ScanOptions _scan;
    private readonly ILogger<WinRmProbe> _logger;

    public WinRmProbe(NetworkTools network, PasswordGuard guard, IOptions<WinRmOptions> options, IOptions<ScanOptions> scan, ILogger<WinRmProbe> logger)
    {
        (_network, _guard, _options, _scan, _logger) = (network, guard, options.Value, scan.Value, logger);
        if (_options.UseNtlm)
        {
            // Read once, before the first sign-in. The system's library mostly comes without NTLM on Linux; Windows ignores this.
            AppContext.SetSwitch("System.Net.Security.UseManagedNtlm", true);
        }
    }

    public int Rank => 1;

    public async Task<Finding?> ReadAsync(IPAddress address, CancellationToken cancellationToken)
    {
        var credentials = _options.Credentials.Where(c => c.AppliesTo(address)).ToList();
        if (credentials.Count == 0 || !await _network.IsOpenAsync(address, _options.Port, cancellationToken))
        {
            return null;
        }

        // Certificates and Kerberos are about names. A wrong one from DNS gets nowhere: the certificate must be for it, and trusted.
        var name = await _network.FindNameAsync(address, cancellationToken) ?? (address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString());
        foreach (var credential in credentials)
        {
            try
            {
                if (await _guard.TryAsync($"WinRM credential {credential.Name}", () => ReadAsync(address, name, credential, cancellationToken), cancellationToken) is { } finding)
                {
                    return finding;
                }
            }
            catch (CredentialRefusedException)
            {
                LogRefused(_logger, address, name, credential.Name);
            }
            catch (HttpRequestException ex) when (ex.InnerException is AuthenticationException)
            {
                LogNotTrusted(_logger, address, name, ex.InnerException.Message);
                return null;
            }
        }

        return null;
    }

    private async Task<Finding?> ReadAsync(IPAddress address, string name, WinRmCredential credential, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_scan.DeviceTimeout);
        var endpoint = new Uri($"https://{name}:{_options.Port}/wsman");

        // Not from IHttpClientFactory: sign-ins belong to the connection, so each computer needs a handler with its own, and it's used once.
        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            MaxConnectionsPerServer = 1,

            // Only Negotiate, so a computer that asks for Basic isn't sent the password.
            Credentials = new CredentialCache { { endpoint, "Negotiate", ToNetworkCredential(credential) } },

            // The address that was scanned, whatever the name resolves to.
            ConnectCallback = async (_, ct) =>
            {
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(address, _options.Port), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = MaxAnswer };
        var client = new WsManClient(http, endpoint);

        async Task<IReadOnlyList<WmiObject>> Read(string className)
        {
            try
            {
                return await client.GetAllAsync(className, limit.Token);
            }
            catch (WsManException ex)
            {
                LogClassFailed(_logger, address, ex.Message);
                return [];
            }
        }

        return await WindowsFacts.ReadAsync(Read, address);
    }

    private static NetworkCredential ToNetworkCredential(WinRmCredential credential) =>
        credential.UserName.Split('\\', 2) is [var domain, var user] ? new NetworkCredential(user, credential.Password, domain) : new NetworkCredential(credential.UserName, credential.Password);

    [LoggerMessage(EventId = 360, Level = LogLevel.Warning, Message = "{Address} ({Name}) refused WinRM credential {Credential}, or Kerberos isn't set up here")]
    private static partial void LogRefused(ILogger logger, IPAddress address, string name, string credential);

    [LoggerMessage(EventId = 361, Level = LogLevel.Warning, Message = "Didn't sign in to {Address}: no trusted certificate for {Name}. {Reason}")]
    private static partial void LogNotTrusted(ILogger logger, IPAddress address, string name, string reason);

    [LoggerMessage(EventId = 362, Level = LogLevel.Warning, Message = "{Address} let the collector in over WinRM, but refused to answer {Reason}")]
    private static partial void LogClassFailed(ILogger logger, IPAddress address, string reason);
}
