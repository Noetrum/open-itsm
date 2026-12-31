using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Kiota.Abstractions;
using Noetrum.Client;
using Noetrum.Client.Models;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Collector;

/// <summary>One run: scans the network and reports the devices to Noetrum, and those that haven't been seen for long.</summary>
internal sealed partial class CollectorSync(
    NetworkScanner scanner, NoetrumClient noetrum, DeviceIdStore store, IOptions<ScanOptions> scan, IOptions<TypeOptions> types,
    TimeProvider timeProvider, ILogger<CollectorSync> logger) : IConnectorSync
{
    /// <summary>Devices that may always be reported missing, so the percentage doesn't stop a small network from losing any.</summary>
    public const int AlwaysAllowedMissing = 5;

    private const int BatchSize = 100;
    private const int PageSize = 1000;

    Task IConnectorSync.RunAsync(CancellationToken cancellationToken) => RunAsync(cancellationToken);

    public async Task<ScanSummary> RunAsync(CancellationToken cancellationToken)
    {
        // Before the scan, so nobody is signed in to while Noetrum can't be reached.
        var known = await GetKnownAsync(cancellationToken);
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
        var (counts, refusedIds) = await ReportAsync(plan.Devices, cancellationToken);
        await ReportSoftwareAsync(plan.Software.Where(s => !refusedIds.Contains(s.Key)), cancellationToken);
        var (missing, refused) = await ReportMissingAsync(known, plan, cancellationToken);
        return Done(new ScanSummary(
            plan.Devices.Count, counts.GetValueOrDefault(CiBatchUpsertOutcome.Created), counts.GetValueOrDefault(CiBatchUpsertOutcome.Matched),
            counts.GetValueOrDefault(CiBatchUpsertOutcome.Updated), counts.GetValueOrDefault(CiBatchUpsertOutcome.Failed), missing, refused));
    }

    private ScanSummary Done(ScanSummary summary)
    {
        LogDone(logger, summary);
        return summary;
    }

    private async Task<(Dictionary<CiBatchUpsertOutcome, int> Counts, HashSet<string?> Refused)> ReportAsync(IReadOnlyList<DiscoveredDevice> devices, CancellationToken cancellationToken)
    {
        var counts = new Dictionary<CiBatchUpsertOutcome, int>();
        var refused = new HashSet<string?>(StringComparer.Ordinal);
        foreach (var batch in devices.Chunk(BatchSize))
        {
            var response = await noetrum.Api.V1.Discovery.Devices.PostAsync(new ReportDevicesRequest { Devices = [.. batch] }, cancellationToken: cancellationToken);
            foreach (var result in response?.Items ?? [])
            {
                var outcome = result.Outcome ?? CiBatchUpsertOutcome.Failed;
                counts[outcome] = counts.GetValueOrDefault(outcome) + 1;
                if (outcome == CiBatchUpsertOutcome.Failed)
                {
                    refused.Add(result.ExternalId);
                    LogRefused(logger, result.ExternalId, Reasons(result.FieldErrors));
                }
            }
        }

        return (counts, refused);
    }

    private async Task ReportSoftwareAsync(IEnumerable<KeyValuePair<string, IReadOnlyList<SoftwareEntry>>> software, CancellationToken cancellationToken)
    {
        foreach (var (externalId, entries) in software)
        {
            try
            {
                await noetrum.Api.V1.Discovery.Devices.Software.PostAsync(SoftwareFacts.Report(externalId, entries), cancellationToken: cancellationToken);
                LogSoftware(logger, externalId, entries.Count);
            }
            catch (ApiException ex) when (ex.ResponseStatusCode is >= 400 and < 500)
            {
                // About this device only; anything else would go wrong for the next one too.
                LogSoftwareRefused(logger, externalId, ex.ResponseStatusCode, ex);
            }
        }
    }

    private async Task<(int Marked, bool Refused)> ReportMissingAsync(List<SyncedItemDto> known, ScanPlan plan, CancellationToken cancellationToken)
    {
        var present = plan.Devices.Select(d => d.ExternalId!).ToHashSet(StringComparer.Ordinal);
        var unseenSince = timeProvider.GetUtcNow() - scan.Value.MissingAfter;
        var missing = known.Where(k => k.MissingSince is null && k.LastSeenAt < unseenSince && !present.Contains(k.ExternalId!)).Select(k => k.ExternalId!).ToList();
        if (missing.Count == 0)
        {
            return (0, false);
        }

        // Finding nothing at all says more about the collector's network than about the devices.
        var allowed = plan.Devices.Count == 0 ? 0 : Math.Max(AlwaysAllowedMissing, known.Count(k => k.MissingSince is null) * scan.Value.MaxMissingPercent / 100);
        if (missing.Count > allowed)
        {
            LogTooMany(logger, missing.Count, known.Count, allowed);
            return (0, true);
        }

        var marked = 0;
        foreach (var batch in missing.Chunk(BatchSize))
        {
            var response = await noetrum.Api.V1.Discovery.Devices.Missing.PostAsync(
                new ReportMissingDevicesRequest { ExternalIds = [.. batch], MakeInactive = scan.Value.MakeMissingInactive }, cancellationToken: cancellationToken);
            marked += response?.Marked ?? 0;
            foreach (var failure in response?.Failed ?? [])
            {
                LogRefused(logger, failure.ExternalId, Reasons(failure.FieldErrors));
            }
        }

        return (marked, false);
    }

    /// <summary>The devices Noetrum has from this collector.</summary>
    private async Task<List<SyncedItemDto>> GetKnownAsync(CancellationToken cancellationToken)
    {
        var known = new List<SyncedItemDto>();
        Guid? after = null;
        do
        {
            var page = await noetrum.Api.V1.Discovery.Devices.GetAsync(r => (r.QueryParameters.After, r.QueryParameters.Limit) = (after, PageSize), cancellationToken);
            known.AddRange((page?.Items ?? []).Where(i => i.ExternalId is not null));
            after = page?.Next;
        }
        while (after is not null);
        return known;
    }

    private static string Reasons(IReadOnlyDictionary<string, IReadOnlyList<string>> errors) =>
        string.Join(" ", errors.Select(e => e.Key.Length == 0 ? string.Join(" ", e.Value) : $"{e.Key}: {string.Join(" ", e.Value)}"));

    [LoggerMessage(EventId = 300, Level = LogLevel.Information, Message = "Scan finished: {Summary}")]
    private static partial void LogDone(ILogger logger, ScanSummary summary);

    [LoggerMessage(EventId = 301, Level = LogLevel.Error, Message = "No device was reported missing: this run would report {Count} of {Known} known devices, more than the {Allowed} allowed. If that's right, raise Scan:MaxMissingPercent for one run")]
    private static partial void LogTooMany(ILogger logger, int count, int known, int allowed);

    [LoggerMessage(EventId = 302, Level = LogLevel.Warning, Message = "Noetrum refused {ExternalId}: {Reasons}")]
    private static partial void LogRefused(ILogger logger, string? externalId, string reasons);

    [LoggerMessage(EventId = 303, Level = LogLevel.Warning, Message = "Skipped {Count} devices without a serial number, machine id or MAC address of their own to recognise them by: {Addresses}")]
    private static partial void LogUnidentified(ILogger logger, int count, string addresses);

    [LoggerMessage(EventId = 304, Level = LogLevel.Information, Message = "Skipped {Count} devices of kind {Kind}: Types:{Kind} names no type for them")]
    private static partial void LogUntyped(ILogger logger, int count, DeviceKind kind);

    [LoggerMessage(EventId = 305, Level = LogLevel.Information, Message = "Would report {Type} {Name} at {Address} as {ExternalId}: {Manufacturer} {Model}, {System} {Version}, {Software} programs")]
    private static partial void LogDryRun(ILogger logger, string? type, string? name, string? address, string? externalId, string? manufacturer, string? model, string? system, string? version, int? software);

    [LoggerMessage(EventId = 306, Level = LogLevel.Debug, Message = "Reported {Count} programs on {ExternalId}")]
    private static partial void LogSoftware(ILogger logger, string externalId, int count);

    [LoggerMessage(EventId = 307, Level = LogLevel.Warning, Message = "Noetrum refused the software on {ExternalId} with status {Status}")]
    private static partial void LogSoftwareRefused(ILogger logger, string externalId, int status, Exception exception);
}

/// <param name="Matched">Items made by people that identification rules recognised and linked.</param>
/// <param name="MissingRefused">Too many devices would have been reported missing, so none were.</param>
internal sealed record ScanSummary(int Found, int Created, int Matched, int Updated, int Failed, int Missing, bool MissingRefused);
