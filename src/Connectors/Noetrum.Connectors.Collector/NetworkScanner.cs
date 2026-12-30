using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Collector;

/// <summary>Reads every address in scope over every protocol.</summary>
internal sealed partial class NetworkScanner(IEnumerable<IDeviceProbe> probes, IOptions<ScanOptions> options, ILogger<NetworkScanner> logger)
{
    private readonly IDeviceProbe[] _probes = [.. probes.OrderBy(p => p.Rank)];

    /// <summary>The devices found, in the order of the targets, which keeps the address reported for a device with several the same.</summary>
    public async Task<IReadOnlyList<(IPAddress Address, Finding Finding)>> ScanAsync(CancellationToken cancellationToken)
    {
        var excluded = options.Value.Exclude.Select(e => AddressRange.Parse(e)!).ToList();
        var addresses = options.Value.Targets.SelectMany(t => AddressRange.Parse(t)!.Addresses()).Distinct().Where(a => !excluded.Any(e => e.Contains(a))).ToList();
        LogStart(logger, addresses.Count);

        var found = new ConcurrentDictionary<int, Finding>();
        await Parallel.ForAsync(0, addresses.Count, new ParallelOptions { MaxDegreeOfParallelism = options.Value.Concurrency, CancellationToken = cancellationToken }, async (i, ct) =>
        {
            var findings = await Task.WhenAll(_probes.Select(p => ReadAsync(p, addresses[i], ct)));
            if (findings.OfType<Finding>().ToList() is { Count: > 0 } known)
            {
                found[i] = known.Aggregate((best, next) => best.Or(next));
            }
        });
        return [.. found.OrderBy(f => f.Key).Select(f => (addresses[f.Key], f.Value))];
    }

    private async Task<Finding?> ReadAsync(IDeviceProbe probe, IPAddress address, CancellationToken cancellationToken)
    {
        try
        {
            return await probe.ReadAsync(address, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // A boundary per device: whatever a strange one answers, the others are still scanned.
            LogProbeFailed(logger, probe.GetType().Name, address, ex);
            return null;
        }
    }

    [LoggerMessage(EventId = 310, Level = LogLevel.Information, Message = "Scanning {Count} addresses")]
    private static partial void LogStart(ILogger logger, int count);

    [LoggerMessage(EventId = 311, Level = LogLevel.Warning, Message = "{Probe} couldn't read {Address}")]
    private static partial void LogProbeFailed(ILogger logger, string probe, IPAddress address, Exception exception);
}
