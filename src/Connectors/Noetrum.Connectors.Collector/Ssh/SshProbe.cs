using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace Noetrum.Connectors.Collector.Ssh;

/// <summary>Reads Linux hosts over SSH, but only signs in to those whose host key it trusts.</summary>
internal sealed partial class SshProbe(
    NetworkTools network, KnownHosts knownHosts, PasswordGuard guard, IOptions<SshOptions> options, IOptions<ScanOptions> scan, ILogger<SshProbe> logger) : IDeviceProbe
{
    /// <summary>Far more than the answer takes; a host could otherwise fill the collector's memory.</summary>
    private const int MaxOutput = 256 * 1024;

    public int Rank => 2;

    public async Task<Finding?> ReadAsync(IPAddress address, CancellationToken cancellationToken)
    {
        var credentials = options.Value.Credentials.Where(c => c.AppliesTo(address)).ToList();
        if (credentials.Count == 0 || !await network.IsOpenAsync(address, options.Value.Port, cancellationToken))
        {
            return null;
        }

        foreach (var credential in credentials)
        {
            try
            {
                var output = credential.Password.Length > 0
                    ? await guard.TryAsync($"SSH credential {credential.Name}", () => RunAsync(address, credential, cancellationToken), cancellationToken)
                    : await RunAsync(address, credential, cancellationToken);
                if (output is null)
                {
                    continue;
                }

                var finding = LinuxFacts.Read(output, address);
                if (finding is null)
                {
                    LogNotLinux(logger, address);
                }

                return finding;
            }
            catch (CredentialRefusedException)
            {
                LogRefused(logger, address, credential.Name);
            }
            catch (HostKeyRefusedException ex)
            {
                LogHostKey(logger, address, ex.Verdict, ex.Fingerprint);
                return null;
            }
        }

        return null;
    }

    private async Task<string?> RunAsync(IPAddress address, SshCredential credential, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(scan.Value.DeviceTimeout);
        using var key = credential.PrivateKeyFile.Length == 0 ? null
            : credential.PrivateKeyPassphrase.Length == 0 ? new PrivateKeyFile(credential.PrivateKeyFile)
            : new PrivateKeyFile(credential.PrivateKeyFile, credential.PrivateKeyPassphrase);
        using AuthenticationMethod method = key is null
            ? new PasswordAuthenticationMethod(credential.UserName, credential.Password)
            : new PrivateKeyAuthenticationMethod(credential.UserName, key);

        var connection = new ConnectionInfo(address.ToString(), options.Value.Port, credential.UserName, method) { Timeout = scan.Value.DeviceTimeout };
        AskForKnownKey(connection, await knownHosts.FindTypesAsync(address, limit.Token));

        using var client = new SshClient(connection);
        HostKeyRefusedException? refused = null;
        client.HostKeyReceived += (_, e) =>
        {
            // The algorithm's name says how it signs; the kind of key is the first thing in the key itself.
            var verdict = knownHosts.Check(address, KeyType(e.HostKey), e.HostKey);
            e.CanTrust = verdict == HostKeyVerdict.Trusted;
            refused = e.CanTrust ? null : new HostKeyRefusedException(verdict, $"SHA256:{e.FingerPrintSHA256}");
        };

        try
        {
            await client.ConnectAsync(limit.Token);
        }
        catch (SshAuthenticationException ex)
        {
            throw new CredentialRefusedException("The host refused the credential.", ex);
        }
        catch (Exception) when (refused is not null)
        {
            throw refused;
        }

        using var command = client.CreateCommand(LinuxFacts.Command(options.Value.UseSudo));
        var running = command.ExecuteAsync(limit.Token);
        var output = await ReadAsync(command.OutputStream, limit.Token);
        if (output is null)
        {
            LogTooMuch(logger, address);
            await limit.CancelAsync();
        }

        await running.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return output ?? string.Empty;
    }

    private static async Task<string?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxOutput];
        var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken);
        return length == buffer.Length ? null : Encoding.UTF8.GetString(buffer, 0, length);
    }

    private static void AskForKnownKey(ConnectionInfo connection, IReadOnlyList<string> types)
    {
        foreach (var algorithm in connection.HostKeyAlgorithms.Keys.ToList())
        {
            var type = algorithm.StartsWith("rsa-", StringComparison.Ordinal) ? "ssh-rsa" : algorithm;
            if (algorithm.Contains("-cert-", StringComparison.Ordinal) || (types.Count > 0 && !types.Contains(type)))
            {
                connection.HostKeyAlgorithms.Remove(algorithm);
            }
        }
    }

    private static string KeyType(byte[] key)
    {
        var length = key.Length < 4 ? 0 : System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(key);
        return length is > 0 and <= 64 && length <= key.Length - 4 ? Encoding.ASCII.GetString(key, 4, length) : throw new SocketException((int)SocketError.ProtocolNotSupported);
    }

    private sealed class HostKeyRefusedException(HostKeyVerdict verdict, string fingerprint) : Exception($"The host key is {verdict}.")
    {
        public HostKeyVerdict Verdict => verdict;

        public string Fingerprint => fingerprint;
    }

    [LoggerMessage(EventId = 351, Level = LogLevel.Warning, Message = "Didn't sign in to {Address}: its host key {Fingerprint} is {Verdict}. If it's the right host, put the key in the known hosts file")]
    private static partial void LogHostKey(ILogger logger, IPAddress address, HostKeyVerdict verdict, string fingerprint);

    [LoggerMessage(EventId = 352, Level = LogLevel.Warning, Message = "{Address} refused SSH credential {Credential}")]
    private static partial void LogRefused(ILogger logger, IPAddress address, string credential);

    [LoggerMessage(EventId = 353, Level = LogLevel.Information, Message = "{Address} let the collector in over SSH, but isn't a Linux host it can read")]
    private static partial void LogNotLinux(ILogger logger, IPAddress address);

    [LoggerMessage(EventId = 354, Level = LogLevel.Warning, Message = "{Address} sent more over SSH than it was asked for")]
    private static partial void LogTooMuch(ILogger logger, IPAddress address);
}
