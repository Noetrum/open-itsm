using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Modules.Metadata.Contracts;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>
/// The protocol that collectors and device agents speak. They say what a device is, never which fields to write, so they keep working
/// when the CMDB's schema changes, and <c>cmdb.discover</c> lets them do nothing else: only hardware, only the caller's own items, and
/// only facts about the device and what's installed on it. What happens then is an ordinary sync, with its identification rules and order of precedence.
/// </summary>
public sealed partial class DiscoveryService(
    CmdbDbContext db, CmdbService cmdb, ITypeSchemaService schemas, ITypeCatalog catalog, ICurrentCaller currentCaller, TimeProvider timeProvider, ILogger<DiscoveryService> logger)
{
    /// <summary>The built-in type that every discoverable type derives from.</summary>
    private const string HardwareType = "hardware";

    /// <summary>The fields to fill in by type key; null for types that aren't concrete hardware.</summary>
    private readonly Dictionary<string, IReadOnlySet<string>?> _hardwareFields = new(StringComparer.Ordinal);

    public async Task<CmdbResult<CiBatchUpsertResponse>> ReportAsync(ReportDevicesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await SourceAsync(cancellationToken) is not { } source)
        {
            return IntegrationsOnly();
        }

        if (request.Devices is not { Count: > 0 and <= CmdbService.MaxBatchUpsert } devices)
        {
            return CmdbError.Invalid("devices", $"Send between 1 and {CmdbService.MaxBatchUpsert} devices.");
        }

        var ids = devices.Select(d => d?.ExternalId).OfType<string>().ToList();
        if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
        {
            return CmdbError.Invalid("devices", "Each external id may appear once per report.");
        }

        if ((await currentCaller.GetAsync(cancellationToken)).AgentDevice is { } own && devices.Any(d => d?.ExternalId != own))
        {
            LogForeignDevice(logger, own, source);
            return CmdbError.Forbidden("An agent's key can report only the device it was issued for.");
        }

        var linkedTypes = await LinkedTypesAsync(source, ids, cancellationToken);
        var results = new CiBatchUpsertResult?[devices.Count];
        var entries = new List<(int Index, CiBatchUpsertEntry Entry)>();
        for (var i = 0; i < devices.Count; i++)
        {
            var (entry, errors) = await ToEntryAsync(devices[i], linkedTypes, cancellationToken);
            if (entry is null)
            {
                results[i] = new CiBatchUpsertResult(devices[i]?.ExternalId ?? string.Empty, CiBatchUpsertOutcome.Failed, null, errors);
            }
            else
            {
                entries.Add((i, entry));
            }
        }

        LogReport(logger, source, devices.Count, devices.Count - entries.Count);
        if (entries.Count > 0)
        {
            var synced = await cmdb.UpsertBatchAsync(new CiBatchUpsertRequest([.. entries.Select(e => e.Entry)], CiBatchUpsertMode.Merge), cancellationToken);
            if (synced.Value is not { } response)
            {
                return synced;
            }

            for (var i = 0; i < entries.Count; i++)
            {
                results[entries[i].Index] = response.Items[i];
            }
        }

        return new CiBatchUpsertResponse([.. results.Select(r => r!)]);
    }

    /// <summary>The caller's own devices. A page can hold fewer than asked for, also none, while there are more.</summary>
    public async Task<CmdbResult<SyncedItemPage>> ListAsync(Guid? after, int? limit, CancellationToken cancellationToken)
    {
        var result = await cmdb.ListSyncedAsync(after, limit, cancellationToken);
        if (result.Value is not { } page)
        {
            return result;
        }

        var devices = new List<SyncedItemDto>(page.Items.Count);
        foreach (var item in page.Items)
        {
            if (await HardwareFieldsAsync(item.TypeKey, cancellationToken) is not null)
            {
                devices.Add(item);
            }
        }

        return new SyncedItemPage(devices, page.Next);
    }

    public async Task<CmdbResult<ReportMissingItemsResponse>> ReportMissingAsync(ReportMissingDevicesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await SourceAsync(cancellationToken) is not { } source)
        {
            return IntegrationsOnly();
        }

        if (request.ExternalIds is not { Count: > 0 and <= CmdbService.MaxBatchUpsert } ids || ids.Any(id => id is null))
        {
            return CmdbError.Invalid("externalIds", $"Send between 1 and {CmdbService.MaxBatchUpsert} ids.");
        }

        // The client may sync other things too, with a key that allows more than this one.
        var linkedTypes = await LinkedTypesAsync(source, ids, cancellationToken);
        var (devices, others) = (new List<string>(), new List<MissingItemFailure>());
        foreach (var id in ids.Distinct(StringComparer.Ordinal))
        {
            if (linkedTypes.TryGetValue(id, out var type) && await HardwareFieldsAsync(type, cancellationToken) is not null)
            {
                devices.Add(id);
            }
            else
            {
                others.Add(new MissingItemFailure(id, CmdbError.NotFound.Errors));
            }
        }

        if (devices.Count == 0)
        {
            return new ReportMissingItemsResponse(0, 0, others);
        }

        var result = await cmdb.ReportMissingAsync(new ReportMissingItemsRequest(devices, request.MakeInactive ? CiStatus.Inactive : null), cancellationToken);
        return result.Value is { } response ? response with { Failed = [.. response.Failed, .. others] } : result;
    }

    private async Task<(CiBatchUpsertEntry? Entry, Dictionary<string, string[]> Errors)> ToEntryAsync(
        DiscoveredDevice? device, Dictionary<string, string> linkedTypes, CancellationToken cancellationToken)
    {
        if (device?.ExternalId is not { } externalId)
        {
            return (null, new() { ["externalId"] = ["Each device needs an externalId."] });
        }

        // Sources disagree about what a device is, and people correct it: once there's an item, its type stands.
        var isLinked = linkedTypes.TryGetValue(externalId, out var linkedType);
        if ((linkedType ?? device.TypeKey) is not { } typeKey || await HardwareFieldsAsync(typeKey, cancellationToken) is not { } known)
        {
            return (null, new() { ["typeKey"] = [isLinked ? "This id belongs to an item that isn't hardware." : "Must be a type derived from hardware that items can have."] });
        }

        var (fields, errors) = DeviceFacts.Read(device);
        if (errors.Count > 0)
        {
            return (null, errors);
        }

        // A server has facts that a phone has no field for.
        foreach (var key in fields.Select(f => f.Key).Where(k => !known.Contains(k)).ToList())
        {
            fields.Remove(key);
        }

        var name = DeviceFacts.Clean(device.Name, ConfigurationItem.NameMaxLength);
        return (new CiBatchUpsertEntry(externalId, new CreateConfigurationItemRequest(typeKey, name, null, null, null, fields)), errors);
    }

    private async Task<Dictionary<string, string>> LinkedTypesAsync(string source, IReadOnlyList<string> externalIds, CancellationToken cancellationToken) =>
        await db.ItemSources.AsNoTracking()
            .Where(s => s.Source == source && externalIds.Contains(s.ExternalId))
            .Join(db.Items, s => s.ItemId, i => i.Id, (s, i) => new { s.ExternalId, i.TypeKey })
            .ToDictionaryAsync(x => x.ExternalId, x => x.TypeKey, StringComparer.Ordinal, cancellationToken);

    private async Task<IReadOnlySet<string>?> HardwareFieldsAsync(string typeKey, CancellationToken cancellationToken)
    {
        if (!_hardwareFields.TryGetValue(typeKey, out var fields))
        {
            fields = await schemas.GetTypeAsync(typeKey, cancellationToken) is { Family: BaseFamily.ConfigurationItem, IsAbstract: false } type && type.Lineage.Contains(HardwareType)
                ? (await catalog.GetFieldsAsync(type.Key, cancellationToken) ?? []).Select(f => f.Key).ToHashSet(StringComparer.Ordinal)
                : null;
            _hardwareFields[typeKey] = fields;
        }

        return fields;
    }

    private async Task<string?> SourceAsync(CancellationToken cancellationToken)
    {
        var caller = await currentCaller.GetAsync(cancellationToken);
        return caller.IsServicePrincipal && caller.ClientId is { Length: > 0 and <= ConfigurationItem.ExternalSourceMaxLength } source ? source : null;
    }

    private static CmdbError IntegrationsOnly() =>
        CmdbError.Forbidden("Only integrations report devices: call with an integration client's token or API key.");

    [LoggerMessage(EventId = 12050, Level = LogLevel.Information, Message = "{Source} reported {Count} devices, {Unusable} of them unusable")]
    private static partial void LogReport(ILogger logger, string source, int count, int unusable);

    [LoggerMessage(EventId = 12055, Level = LogLevel.Warning, Message = "Refused a report from the agent of device {ExternalId} of {Source}: it names another device")]
    private static partial void LogForeignDevice(ILogger logger, string externalId, string source);
}
