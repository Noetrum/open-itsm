using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Collector;

/// <summary>One run: scans the network and reports the devices to Noetrum, and those that haven't been seen for long.</summary>
internal sealed partial class CollectorSync(
    NetworkScanner scanner, DeviceReporter reporter, DeviceIdStore store, IOptions<ScanOptions> scan, IOptions<TypeOptions> types,
    TimeProvider timeProvider, ILogger<CollectorSync> logger) : IConnectorSync
{
    Task IConnectorSync.RunAsync(CancellationToken cancellationToken) => RunAsync(cancellationToken);

    public async Task<ScanSummary> RunAsync(CancellationToken cancellationToken)
    {
        // Before the scan, so nobody is signed in to while Noetrum can't be reached.
        var known = await reporter.GetKnownAsync(cancellationToken);
        var ids = await store.LoadAsync(cancellationToken);
        var found = await scanner.ScanAsync(cancellationToken);
        var plan = ScanPlan.Create(found, types.Value, ids, known.Select(k => k.ExternalId!).ToHashSet(StringComparer.Ordinal));
        if (plan.Unidentified.Count > 0)
        {
            LogUnidentified(logger, plan.Unidentified.Count, string.Join(", ", plan.Unidentified.Take(20)));
        }

        foreach (var (kind, count) in plan.Untyped)
        {
            LogUntyped(logger, count, kind);
        }

        if (scan.Value.DryRun)
        {
            foreach (var d in plan.Devices)
            {
                LogDryRun(logger, d.TypeKey, d.Name, d.IpAddress, d.ExternalId, d.Manufacturer, d.Model, d.OperatingSystem, d.OsVersion, plan.Software.GetValueOrDefault(d.ExternalId!)?.Count);
            }

            return Done(new ScanSummary(plan.Devices.Count, 0, 0, 0, 0, 0, false));
        }

        // Saved first: an id that was reported but forgotten would come back as another device.
        await store.SaveAsync(ids, cancellationToken);
        var counts = await reporter.ReportAsync(plan.Devices, plan.Software, cancellationToken);
        var present = plan.Devices.Select(d => d.ExternalId!).ToHashSet(StringComparer.Ordinal);
        var unseenSince = timeProvider.GetUtcNow() - scan.Value.MissingAfter;
        List<string> gone = [.. known.Where(k => k.MissingSince is null && k.LastSeenAt < unseenSince && !present.Contains(k.ExternalId!)).Select(k => k.ExternalId!)];
        var (missing, refused) = await reporter.ReportMissingAsync(
            gone, known, plan.Devices.Count, scan.Value.MaxMissingPercent, "Scan:MaxMissingPercent", scan.Value.MakeMissingInactive, cancellationToken);
        return Done(new ScanSummary(plan.Devices.Count, counts.Created, counts.Matched, counts.Updated, counts.Failed, missing, refused));
    }

    private ScanSummary Done(ScanSummary summary)
    {
        LogDone(logger, summary);
        return summary;
    }

    [LoggerMessage(EventId = 300, Level = LogLevel.Information, Message = "Scan finished: {Summary}")]
    private static partial void LogDone(ILogger logger, ScanSummary summary);

    [LoggerMessage(EventId = 303, Level = LogLevel.Warning, Message = "Skipped {Count} devices without a serial number, machine id or MAC address of their own to recognise them by: {Addresses}")]
    private static partial void LogUnidentified(ILogger logger, int count, string addresses);

    [LoggerMessage(EventId = 304, Level = LogLevel.Information, Message = "Skipped {Count} devices of kind {Kind}: Types:{Kind} names no type for them")]
    private static partial void LogUntyped(ILogger logger, int count, DeviceKind kind);

    [LoggerMessage(EventId = 305, Level = LogLevel.Information, Message = "Would report {Type} {Name} at {Address} as {ExternalId}: {Manufacturer} {Model}, {System} {Version}, {Software} programs")]
    private static partial void LogDryRun(ILogger logger, string? type, string? name, string? address, string? externalId, string? manufacturer, string? model, string? system, string? version, int? software);

}

/// <param name="Matched">Items made by people that identification rules recognised and linked.</param>
/// <param name="MissingRefused">Too many devices would have been reported missing, so none were.</param>
internal sealed record ScanSummary(int Found, int Created, int Matched, int Updated, int Failed, int Missing, bool MissingRefused);
