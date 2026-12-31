using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Abstractions;
using Noetrum.Client;
using Noetrum.Client.Models;

namespace Noetrum.Connectors.Devices;

/// <summary>Tells Noetrum which devices there are, what's on them and which are gone, through its discovery API.</summary>
internal sealed partial class DeviceReporter(NoetrumClient noetrum, ILogger<DeviceReporter> logger)
{
    /// <summary>Devices that may always be reported missing, so the percentage doesn't stop a small fleet from losing any.</summary>
    public const int AlwaysAllowedMissing = 5;

    private const int BatchSize = 100;
    private const int PageSize = 1000;

    /// <summary>The devices Noetrum has from this integration client.</summary>
    public async Task<List<SyncedItemDto>> GetKnownAsync(CancellationToken cancellationToken)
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

    /// <param name="software">What's installed, by external id. Not sent for devices that Noetrum refuses.</param>
    public async Task<ReportCounts> ReportAsync(
        IReadOnlyList<DiscoveredDevice> devices, IReadOnlyDictionary<string, IReadOnlyList<SoftwareEntry>> software, CancellationToken cancellationToken)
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

        foreach (var (externalId, entries) in software.Where(s => !refused.Contains(s.Key)))
        {
            await ReportSoftwareAsync(externalId, entries, cancellationToken);
        }

        return new ReportCounts(
            counts.GetValueOrDefault(CiBatchUpsertOutcome.Created), counts.GetValueOrDefault(CiBatchUpsertOutcome.Matched),
            counts.GetValueOrDefault(CiBatchUpsertOutcome.Updated), counts.GetValueOrDefault(CiBatchUpsertOutcome.Failed));
    }

    /// <summary>Reports known devices as gone, unless there are suspiciously many.</summary>
    /// <param name="found">How many devices this run found. None at all says more about the run than about the devices.</param>
    /// <param name="setting">The name of the setting with <paramref name="maxPercent"/>.</param>
    public async Task<(int Marked, bool Refused)> ReportMissingAsync(
        IReadOnlyList<string> missing, IReadOnlyList<SyncedItemDto> known, int found, int maxPercent, string setting, bool makeInactive, CancellationToken cancellationToken)
    {
        if (missing.Count == 0)
        {
            return (0, false);
        }

        var allowed = found == 0 ? 0 : Math.Max(AlwaysAllowedMissing, known.Count(k => k.MissingSince is null) * maxPercent / 100);
        if (missing.Count > allowed)
        {
            LogTooMany(logger, missing.Count, known.Count, allowed, setting);
            return (0, true);
        }

        var marked = 0;
        foreach (var batch in missing.Chunk(BatchSize))
        {
            var response = await noetrum.Api.V1.Discovery.Devices.Missing.PostAsync(
                new ReportMissingDevicesRequest { ExternalIds = [.. batch], MakeInactive = makeInactive }, cancellationToken: cancellationToken);
            marked += response?.Marked ?? 0;
            foreach (var failure in response?.Failed ?? [])
            {
                LogRefused(logger, failure.ExternalId, Reasons(failure.FieldErrors));
            }
        }

        return (marked, false);
    }

    private async Task ReportSoftwareAsync(string externalId, IReadOnlyList<SoftwareEntry> entries, CancellationToken cancellationToken)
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

    private static string Reasons(IReadOnlyDictionary<string, IReadOnlyList<string>> errors) =>
        string.Join(" ", errors.Select(e => e.Key.Length == 0 ? string.Join(" ", e.Value) : $"{e.Key}: {string.Join(" ", e.Value)}"));

    [LoggerMessage(EventId = 301, Level = LogLevel.Error, Message = "No device was reported missing: this run would report {Count} of {Known} known devices, more than the {Allowed} allowed. If that's right, raise {Setting} for one run")]
    private static partial void LogTooMany(ILogger logger, int count, int known, int allowed, string setting);

    [LoggerMessage(EventId = 302, Level = LogLevel.Warning, Message = "Noetrum refused {ExternalId}: {Reasons}")]
    private static partial void LogRefused(ILogger logger, string? externalId, string reasons);

    [LoggerMessage(EventId = 306, Level = LogLevel.Debug, Message = "Reported {Count} programs on {ExternalId}")]
    private static partial void LogSoftware(ILogger logger, string externalId, int count);

    [LoggerMessage(EventId = 307, Level = LogLevel.Warning, Message = "Noetrum refused the software on {ExternalId} with status {Status}")]
    private static partial void LogSoftwareRefused(ILogger logger, string externalId, int status, Exception exception);
}

/// <param name="Matched">Items made by people that identification rules recognised and linked.</param>
internal sealed record ReportCounts(int Created, int Matched, int Updated, int Failed);
