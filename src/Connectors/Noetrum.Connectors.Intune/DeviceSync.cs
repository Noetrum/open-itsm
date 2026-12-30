using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Client;
using Noetrum.Client.Models;
using Noetrum.Connectors.Core;
using Noetrum.Connectors.Graph;

namespace Noetrum.Connectors.Intune;

/// <summary>One run: reads the devices, compares them with what was synced before, and sends the result to Noetrum.</summary>
internal sealed partial class DeviceSync(
    GraphDeviceClient graph, NoetrumClient noetrum, IOptions<TenantOptions> tenant, IOptions<IntuneOptions> intune, IOptions<SyncOptions> sync, ILogger<DeviceSync> logger)
    : IConnectorSync
{
    /// <summary>Intune names a device's user by Entra object id, so Noetrum must identify sign-ins by it (<c>Security:SubjectClaimType</c>).</summary>
    public const string SubjectClaim = "oid";

    /// <summary>Items that may always be reported missing, so the percentage doesn't stop a small fleet from losing any.</summary>
    public const int AlwaysAllowedMissing = 5;

    private const int BatchSize = 100;
    private const int PageSize = 1000;

    Task IConnectorSync.RunAsync(CancellationToken cancellationToken) => RunAsync(cancellationToken);

    public async Task<SyncSummary> RunAsync(CancellationToken cancellationToken)
    {
        var devices = await graph.GetDevicesAsync(cancellationToken);
        var known = await GetKnownAsync(cancellationToken);
        var plan = DevicePlan.Create(devices, intune.Value, known);
        if (plan.Unknown > 0)
        {
            LogUnknown(logger, plan.Unknown);
        }

        if (plan.Repeated > 0)
        {
            LogRepeated(logger, plan.Repeated);
        }

        var counts = new Dictionary<CiBatchUpsertOutcome, int>();
        foreach (var batch in plan.Items.Chunk(BatchSize))
        {
            var response = await noetrum.Api.V1.Cmdb.Items.External.PostAsync(
                new CiBatchUpsertRequest { Mode = CiBatchUpsertMode.Merge, Issuer = tenant.Value.Issuer, SubjectClaim = SubjectClaim, Items = [.. batch] }, cancellationToken: cancellationToken);
            foreach (var result in response?.Items ?? [])
            {
                var outcome = result.Outcome ?? CiBatchUpsertOutcome.Failed;
                counts[outcome] = counts.GetValueOrDefault(outcome) + 1;
                if (outcome == CiBatchUpsertOutcome.Failed)
                {
                    LogFailed(logger, result.ExternalId, Reasons(result.FieldErrors));
                }
            }
        }

        var allowed = Math.Max(AlwaysAllowedMissing, known.Count * sync.Value.MaxMissingPercent / 100);
        var refused = plan.Missing.Count > allowed;
        if (refused)
        {
            LogTooMany(logger, plan.Missing.Count, known.Count, allowed);
        }

        var missing = refused ? 0 : await ReportMissingAsync(plan.Missing, cancellationToken);
        var summary = new SyncSummary(
            counts.GetValueOrDefault(CiBatchUpsertOutcome.Created), counts.GetValueOrDefault(CiBatchUpsertOutcome.Matched),
            counts.GetValueOrDefault(CiBatchUpsertOutcome.Updated), counts.GetValueOrDefault(CiBatchUpsertOutcome.Failed), missing, refused);
        LogDone(logger, summary);
        return summary;
    }

    private async Task<int> ReportMissingAsync(IReadOnlyList<string> externalIds, CancellationToken cancellationToken)
    {
        CiStatus? status = sync.Value.MissingDevices switch
        {
            MissingDevices.Inactive => CiStatus.Inactive,
            MissingDevices.Retired => CiStatus.Retired,
            _ => null,
        };
        var marked = 0;
        foreach (var batch in externalIds.Chunk(BatchSize))
        {
            var response = await noetrum.Api.V1.Cmdb.Items.External.Missing.PostAsync(
                new ReportMissingItemsRequest { ExternalIds = [.. batch], Status = status }, cancellationToken: cancellationToken);
            marked += response?.Marked ?? 0;
            foreach (var failure in response?.Failed ?? [])
            {
                LogFailed(logger, failure.ExternalId, Reasons(failure.FieldErrors));
            }
        }

        return marked;
    }

    /// <summary>The items this connector synced earlier that aren't recorded as missing yet.</summary>
    private async Task<List<string>> GetKnownAsync(CancellationToken cancellationToken)
    {
        var known = new List<string>();
        Guid? after = null;
        do
        {
            var page = await noetrum.Api.V1.Cmdb.Items.External.GetAsync(
                r => (r.QueryParameters.After, r.QueryParameters.Limit) = (after, PageSize), cancellationToken);
            known.AddRange((page?.Items ?? []).Where(i => i.MissingSince is null).Select(i => i.ExternalId!));
            after = page?.Next;
        }
        while (after is not null);
        return known;
    }

    private static string Reasons(IReadOnlyDictionary<string, IReadOnlyList<string>> errors) =>
        string.Join(" ", errors.Select(e => e.Key.Length == 0 ? string.Join(" ", e.Value) : $"{e.Key}: {string.Join(" ", e.Value)}"));

    [LoggerMessage(EventId = 210, Level = LogLevel.Information, Message = "Sync finished: {Summary}")]
    private static partial void LogDone(ILogger logger, SyncSummary summary);

    [LoggerMessage(EventId = 211, Level = LogLevel.Error, Message = "No device was reported missing: this run would report {Count} of {Known} synced items, more than the {Allowed} allowed. If that's right, raise Sync:MaxMissingPercent for one run")]
    private static partial void LogTooMany(ILogger logger, int count, int known, int allowed);

    [LoggerMessage(EventId = 212, Level = LogLevel.Warning, Message = "Noetrum refused {ExternalId}: {Reasons}")]
    private static partial void LogFailed(ILogger logger, string? externalId, string reasons);

    [LoggerMessage(EventId = 213, Level = LogLevel.Warning, Message = "Skipped {Count} devices: Intune doesn't say which operating system they run")]
    private static partial void LogUnknown(ILogger logger, int count);

    [LoggerMessage(EventId = 214, Level = LogLevel.Information, Message = "Ignored {Count} older enrolments of devices that are in Intune more than once")]
    private static partial void LogRepeated(ILogger logger, int count);
}

/// <param name="Matched">Items made by people that identification rules recognised and linked.</param>
/// <param name="MissingRefused">Too many devices would have been reported missing, so none were.</param>
internal sealed record SyncSummary(int Created, int Matched, int Updated, int Failed, int Missing, bool MissingRefused);
