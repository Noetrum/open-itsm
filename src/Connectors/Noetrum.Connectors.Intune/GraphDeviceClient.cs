using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Connectors.Graph;

namespace Noetrum.Connectors.Intune;

/// <summary>Reads the devices Intune manages from Microsoft Graph.</summary>
internal sealed class GraphDeviceClient(
    IHttpClientFactory httpClientFactory, IOptions<TenantOptions> options, TimeProvider timeProvider, ILogger<GraphDeviceClient> logger)
    : GraphClient(httpClientFactory, options.Value, timeProvider, logger)
{
    private readonly ILogger _logger = logger;

    public async Task<IReadOnlyList<IntuneDevice>> GetDevicesAsync(CancellationToken cancellationToken)
    {
        var devices = await ReadAllAsync<IntuneDevice>(
            "deviceManagement/managedDevices?$select=id,userId,deviceName,managedDeviceOwnerType,lastSyncDateTime,operatingSystem,osVersion,"
            + "serialNumber,manufacturer,model,imei,phoneNumber,wiFiMacAddress,totalStorageSpaceInBytes",
            cancellationToken);
        LogRead(_logger, devices.Count, "devices");
        return devices;
    }
}

/// <summary>A managed device, with Graph's own property names. Intune leaves out or blanks what it doesn't know.</summary>
/// <param name="Id">Changes when the device is enrolled again, for example after a wipe.</param>
/// <param name="UserId">Entra object id of the primary user; blank for shared devices.</param>
internal sealed record IntuneDevice(
    string Id,
    string? UserId = null,
    string? DeviceName = null,
    string? ManagedDeviceOwnerType = null,
    DateTimeOffset? LastSyncDateTime = null,
    string? OperatingSystem = null,
    string? OsVersion = null,
    string? SerialNumber = null,
    string? Manufacturer = null,
    string? Model = null,
    string? Imei = null,
    string? PhoneNumber = null,
    string? WiFiMacAddress = null,
    long? TotalStorageSpaceInBytes = null);
