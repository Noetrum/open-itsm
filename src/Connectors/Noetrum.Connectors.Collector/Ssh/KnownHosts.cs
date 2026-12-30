using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Collector.Ssh;

internal enum HostKeyVerdict
{
    Trusted,
    Unknown,

    /// <summary>Another key than the known one: the host was reinstalled, or something else answers in its place.</summary>
    Changed,
    Revoked,
}

/// <summary>The keys of hosts that may be signed in to, in OpenSSH's <c>known_hosts</c> format, as <c>ssh-keyscan</c> writes it.</summary>
internal sealed partial class KnownHosts : IDisposable
{
    private readonly string _path;
    private readonly int _port;
    private readonly bool _trustNew;
    private readonly ILogger<KnownHosts> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public KnownHosts(IOptions<SshOptions> ssh, IOptions<ScanOptions> scan, ILogger<KnownHosts> logger)
    {
        var file = ssh.Value.KnownHostsFile;
        _path = Path.GetFullPath(string.IsNullOrWhiteSpace(file) ? Path.Combine(scan.Value.StatePath, "known_hosts") : file);
        (_port, _trustNew, _logger) = (ssh.Value.Port, ssh.Value.TrustNewHosts, logger);
    }

    public void Dispose() => _lock.Dispose();

    /// <summary>The kinds of key known for a host, to ask it for one of those. A host has several, and offers any of them.</summary>
    public async Task<IReadOnlyList<string>> FindTypesAsync(IPAddress address, CancellationToken cancellationToken) =>
        [.. (await ReadAsync(cancellationToken)).Where(e => !e.IsRevoked && e.Hosts.Contains(HostName(address))).Select(e => e.Type).Distinct(StringComparer.Ordinal)];

    /// <summary>Checks the key a host showed. Remembers a new host's, if those are to be trusted.</summary>
    public HostKeyVerdict Check(IPAddress address, string type, byte[] key)
    {
        // The SSH library asks from an event, which can't wait for a task.
        _lock.Wait();
        try
        {
            var (host, encoded) = (HostName(address), Convert.ToBase64String(key));
            var entries = File.Exists(_path) ? Parse(File.ReadAllLines(_path)) : [];
            if (entries.Any(e => e.IsRevoked && e.Key == encoded))
            {
                return HostKeyVerdict.Revoked;
            }

            var known = entries.Where(e => !e.IsRevoked && e.Hosts.Contains(host)).ToList();
            if (known.Count > 0)
            {
                return known.Any(e => e.Key == encoded) ? HostKeyVerdict.Trusted : HostKeyVerdict.Changed;
            }

            if (!_trustNew)
            {
                return HostKeyVerdict.Unknown;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.AppendAllText(_path, $"{host} {type} {encoded}\n");
            return HostKeyVerdict.Trusted;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<List<Entry>> ReadAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            return File.Exists(_path) ? Parse(await File.ReadAllLinesAsync(_path, cancellationToken)) : [];
        }
        finally
        {
            _lock.Release();
        }
    }

    private List<Entry> Parse(string[] lines)
    {
        var entries = new List<Entry>();
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#'))
        {
            var parts = line.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            var isRevoked = parts[0] == "@revoked";
            if (isRevoked)
            {
                parts = parts[1..];
            }

            if (parts.Length < 3 || parts[0][0] is '@' or '|')
            {
                LogUnusable(_logger, _path);
                continue;
            }

            entries.Add(new Entry(parts[0].Split(','), parts[1], parts[2], isRevoked));
        }

        return entries;
    }

    private string HostName(IPAddress address) => _port == 22 ? address.ToString() : $"[{address}]:{_port}";

    [LoggerMessage(EventId = 350, Level = LogLevel.Warning, Message = "Ignored a line in {Path}: hashed host names and certificate authorities aren't supported. Run ssh-keyscan without -H")]
    private static partial void LogUnusable(ILogger logger, string path);

    private sealed record Entry(string[] Hosts, string Type, string Key, bool IsRevoked);
}
