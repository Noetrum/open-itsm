using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Kiota.Abstractions;
using Noetrum.Client;
using Noetrum.Client.Models;

namespace Noetrum.Connectors.Agent;

/// <summary>One run: reports this computer, enrolling it first if need be, and renews its key when that's due.</summary>
internal sealed partial class AgentRun(
    ILocalDevice device, StateStore store, NoetrumClients clients, IOptions<ServerOptions> server, IOptions<AgentOptions> options, IOptions<TypeOptions> types,
    TimeProvider timeProvider, ILogger<AgentRun> logger)
{
    /// <returns>Whether the device was reported, or would have been.</returns>
    public async Task<bool> RunAsync(CancellationToken cancellationToken)
    {
        var url = server.Value.Url!;
        var state = await store.LoadAsync(cancellationToken);
        var (finding, address) = await device.ReadAsync(state?.MacAddress, cancellationToken);
        var keys = DeviceKeys.Of(finding);
        if (state is not null && (state.Server != url || !state.IsOf(keys)))
        {
            LogOtherDevice(logger, state.ExternalId, state.Server);
            state = null;
        }

        // The id stays what it was when the device enrolled, also if its serial number can't be read today.
        if ((state?.ExternalId ?? keys.All.FirstOrDefault()) is not { } externalId)
        {
            LogUnidentified(logger);
            return false;
        }

        if (types.Value.For(finding.Kind ?? DeviceKind.Computer) is not { } type)
        {
            LogUntyped(logger, finding.Kind);
            return false;
        }

        var report = DeviceReport.Create(externalId, finding, address, type);
        if (options.Value.DryRun)
        {
            if (await ReadSoftwareAsync(cancellationToken) is { } installed && logger.IsEnabled(LogLevel.Information))
            {
                var names = string.Join(", ", installed.Select(s => $"{s.Name} {s.Version}".Trim()));
                LogDryRunSoftware(logger, installed.Count, names);
            }

            LogDryRun(logger, type, report.Name, externalId, report.SerialNumber, report.MacAddress, address, report.Manufacturer, report.Model, report.OperatingSystem, report.OsVersion, report.CpuCores, report.MemoryGb, report.DiskGb);
            return true;
        }

        var outcome = await ReportAsKnownAsync(state, report, cancellationToken);
        if (outcome.Result is null)
        {
            outcome = await ReportAsNewAsync(url, keys, report, cancellationToken);
        }

        if (outcome is not { State: { } current, Result: { } result })
        {
            return false;
        }

        if (current.MacAddress != report.MacAddress)
        {
            current = current with { MacAddress = report.MacAddress };
            await store.SaveAsync(current, cancellationToken);
        }

        // Its own key works, so the one that's on every device can go.
        if (store.ForgetEnrolmentKey())
        {
            LogEnrolmentKeyRemoved(logger);
        }

        await RenewAsync(current, cancellationToken);
        if (result.Outcome is null or CiBatchUpsertOutcome.Failed)
        {
            LogRefused(logger, externalId, string.Join(" ", result.FieldErrors.Select(e => $"{e.Key}: {string.Join(" ", e.Value)}")));
            return false;
        }

        LogReported(logger, report.Name, externalId, result.Outcome.Value);
        return await ReportSoftwareAsync(current.Key, externalId, cancellationToken);
    }

    private async Task<IReadOnlyList<SoftwareEntry>?> ReadSoftwareAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.ReportSoftware)
        {
            return null;
        }

        try
        {
            var software = await device.ReadSoftwareAsync(cancellationToken);
            if (software is null)
            {
                LogNoSoftwareList(logger);
            }

            return software;
        }
        catch (Exception ex) when (ex is TimeoutException or JsonException or InvalidOperationException or Win32Exception or IOException)
        {
            // The device itself is worth reporting without it.
            LogSoftwareUnreadable(logger, ex);
            return null;
        }
    }

    /// <returns>Whether it was reported, or there was nothing to report.</returns>
    private async Task<bool> ReportSoftwareAsync(StoredKey key, string externalId, CancellationToken cancellationToken)
    {
        if (await ReadSoftwareAsync(cancellationToken) is not { } software)
        {
            return true;
        }

        try
        {
            var response = await clients.For(key.Value).Api.V1.Discovery.Devices.Software.PostAsync(SoftwareFacts.Report(externalId, software), cancellationToken: cancellationToken);
            LogSoftwareReported(logger, response?.Installed, response?.Added, response?.Removed);
            return true;
        }
        catch (ApiException ex)
        {
            LogSoftwareRefused(logger, ex.ResponseStatusCode, ex);
            return false;
        }
    }

    /// <summary>Reports with the keys from earlier runs, the newest first. The state's key is then the one that worked.</summary>
    private async Task<(AgentState? State, CiBatchUpsertResult? Result)> ReportAsKnownAsync(AgentState? state, DiscoveredDevice report, CancellationToken cancellationToken)
    {
        if (state?.NextKey is { } next && await ReportAsync(next, report, cancellationToken) is { } first)
        {
            var renewed = state with { Key = next, NextKey = null };
            await store.SaveAsync(renewed, cancellationToken);
            return (renewed, first);
        }

        return state is null ? default : (state, await ReportAsync(state.Key, report, cancellationToken));
    }

    private async Task<(AgentState? State, CiBatchUpsertResult? Result)> ReportAsNewAsync(Uri url, DeviceKeys keys, DiscoveredDevice report, CancellationToken cancellationToken)
    {
        if (await store.LoadEnrolmentKeyAsync(cancellationToken) is not { } enrolmentKey)
        {
            LogNoEnrolmentKey(logger, report.ExternalId);
            return default;
        }

        AgentKeyDto? issued;
        try
        {
            issued = await clients.For(enrolmentKey).Api.V1.Discovery.Agents.PostAsync(
                new EnrolAgentRequest { ExternalId = report.ExternalId, Name = report.Name }, cancellationToken: cancellationToken);
        }
        catch (ApiException ex) when (ex.ResponseStatusCode == 409)
        {
            LogAlreadyEnrolled(logger, report.ExternalId, ex.Message);
            return default;
        }
        catch (ApiException ex) when (ex.ResponseStatusCode == 401)
        {
            LogEnrolmentKeyRefused(logger);
            return default;
        }

        var key = ToStored(issued);
        LogEnrolled(logger, report.ExternalId, key.ExpiresAt);

        // Saved before it's used: using it is what makes it the device's only key.
        var state = new AgentState(url, report.ExternalId!, keys, report.MacAddress, key);
        await store.SaveAsync(state, cancellationToken);
        return (state, await ReportAsync(key, report, cancellationToken));
    }

    /// <returns>Null when the key isn't accepted. Anything else that goes wrong is for the next run.</returns>
    private async Task<CiBatchUpsertResult?> ReportAsync(StoredKey key, DiscoveredDevice report, CancellationToken cancellationToken)
    {
        try
        {
            var response = await clients.For(key.Value).Api.V1.Discovery.Devices.PostAsync(new ReportDevicesRequest { Devices = [report] }, cancellationToken: cancellationToken);
            return response?.Items is [var result] ? result : throw new InvalidDataException("Noetrum's answer to the report is incomplete.");
        }
        catch (ApiException ex) when (ex.ResponseStatusCode == 401)
        {
            LogKeyRefused(logger, report.ExternalId, key.ExpiresAt);
            return null;
        }
    }

    private async Task RenewAsync(AgentState state, CancellationToken cancellationToken)
    {
        if (!state.Key.IsDueForRenewal(timeProvider.GetUtcNow()))
        {
            return;
        }

        try
        {
            var next = ToStored(await clients.For(state.Key.Value).Api.V1.Discovery.Agents.Renew.PostAsync(cancellationToken: cancellationToken));
            await store.SaveAsync(state with { NextKey = next }, cancellationToken);
            LogRenewed(logger, state.ExternalId, next.ExpiresAt);
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException)
        {
            // The report arrived, and the current key works for weeks more.
            LogRenewalFailed(logger, state.Key.ExpiresAt, ex);
        }
    }

    private StoredKey ToStored(AgentKeyDto? issued) =>
        issued is { Key: { Length: > 0 } key, ExpiresAt: { } expiresAt } ? new StoredKey(key, timeProvider.GetUtcNow(), expiresAt)
            : throw new InvalidDataException("Noetrum's answer has no key.");

    [LoggerMessage(EventId = 400, Level = LogLevel.Information, Message = "Reported {Name} as {ExternalId}: {Outcome}")]
    private static partial void LogReported(ILogger logger, string? name, string externalId, CiBatchUpsertOutcome outcome);

    [LoggerMessage(EventId = 401, Level = LogLevel.Error, Message = "Noetrum refused the report of {ExternalId}: {Reasons}")]
    private static partial void LogRefused(ILogger logger, string externalId, string reasons);

    [LoggerMessage(EventId = 402, Level = LogLevel.Information, Message = "Enrolled as {ExternalId}; the key is valid until {ExpiresAt}")]
    private static partial void LogEnrolled(ILogger logger, string? externalId, DateTimeOffset expiresAt);

    [LoggerMessage(EventId = 403, Level = LogLevel.Information, Message = "Removed the enrolment key, which this device no longer needs")]
    private static partial void LogEnrolmentKeyRemoved(ILogger logger);

    [LoggerMessage(EventId = 404, Level = LogLevel.Information, Message = "Renewed the key of {ExternalId}; the next one is valid until {ExpiresAt}")]
    private static partial void LogRenewed(ILogger logger, string externalId, DateTimeOffset expiresAt);

    [LoggerMessage(EventId = 405, Level = LogLevel.Warning, Message = "Couldn't renew the key, which is valid until {ExpiresAt}; trying again in the next run")]
    private static partial void LogRenewalFailed(ILogger logger, DateTimeOffset expiresAt, Exception exception);

    [LoggerMessage(EventId = 406, Level = LogLevel.Warning, Message = "Noetrum no longer accepts a key of {ExternalId} that was valid until {ExpiresAt}")]
    private static partial void LogKeyRefused(ILogger logger, string? externalId, DateTimeOffset expiresAt);

    [LoggerMessage(EventId = 407, Level = LogLevel.Error, Message = "This device ({ExternalId}) has to enrol, but there's no enrolment key. Set one with 'noetrum-agent configure'")]
    private static partial void LogNoEnrolmentKey(ILogger logger, string? externalId);

    [LoggerMessage(EventId = 408, Level = LogLevel.Error, Message = "This device can't enrol as {ExternalId}: {Reason} If it was reinstalled, release it on the integration client's page in Noetrum")]
    private static partial void LogAlreadyEnrolled(ILogger logger, string? externalId, string reason);

    [LoggerMessage(EventId = 409, Level = LogLevel.Error, Message = "Noetrum doesn't accept the enrolment key: it expired, was revoked, or its client is disabled")]
    private static partial void LogEnrolmentKeyRefused(ILogger logger);

    [LoggerMessage(EventId = 410, Level = LogLevel.Warning, Message = "The saved key is for {ExternalId} at {Server}, not for this device and server. Enrolling again")]
    private static partial void LogOtherDevice(ILogger logger, string externalId, Uri server);

    [LoggerMessage(EventId = 411, Level = LogLevel.Error, Message = "This device has no serial number, machine id or MAC address of its own to recognise it by. Is the agent running as an administrator?")]
    private static partial void LogUnidentified(ILogger logger);

    [LoggerMessage(EventId = 412, Level = LogLevel.Error, Message = "Types:{Kind} names no type for this device")]
    private static partial void LogUntyped(ILogger logger, DeviceKind? kind);

    [LoggerMessage(EventId = 413, Level = LogLevel.Information, Message = "Would report {Type} {Name} as {ExternalId}: serial number {SerialNumber}, {MacAddress}, {Address}, {Manufacturer} {Model}, {System} {Version}, {Cores} cores, {MemoryGb} GB memory, {DiskGb} GB disk")]
    private static partial void LogDryRun(ILogger logger, string type, string? name, string externalId, string? serialNumber, string? macAddress, string? address, string? manufacturer, string? model, string? system, string? version, long? cores, long? memoryGb, long? diskGb);

    [LoggerMessage(EventId = 414, Level = LogLevel.Information, Message = "Reported {Count} installed programs: {Added} new, {Removed} gone")]
    private static partial void LogSoftwareReported(ILogger logger, int? count, int? added, int? removed);

    [LoggerMessage(EventId = 415, Level = LogLevel.Error, Message = "Noetrum refused the installed software with status {Status}")]
    private static partial void LogSoftwareRefused(ILogger logger, int status, Exception exception);

    [LoggerMessage(EventId = 416, Level = LogLevel.Warning, Message = "Couldn't read which software is installed")]
    private static partial void LogSoftwareUnreadable(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 417, Level = LogLevel.Information, Message = "This system has no package manager the agent knows, so installed software isn't reported")]
    private static partial void LogNoSoftwareList(ILogger logger);

    [LoggerMessage(EventId = 418, Level = LogLevel.Information, Message = "Would report {Count} installed programs: {Software}")]
    private static partial void LogDryRunSoftware(ILogger logger, int count, string software);
}
