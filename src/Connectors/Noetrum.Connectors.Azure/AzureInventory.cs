using Microsoft.Extensions.Options;
using Noetrum.Client.Models;
using Noetrum.Connectors.Devices;

namespace Noetrum.Connectors.Azure;

/// <summary>The virtual machines in Azure.</summary>
internal sealed class AzureInventory(ResourceGraphClient azure, IOptions<AzureOptions> options) : IInventory
{
    /// <summary><c>extended.instanceView</c> is what the agent inside the machine last said; it's empty until the machine has run.</summary>
    internal const string MachinesQuery = """
        Resources
        | where type =~ 'microsoft.compute/virtualmachines'
        | extend view = properties.extended.instanceView, os = properties.storageProfile.osDisk
        | project id = tolower(id), name, vmId = tostring(properties.vmId), size = tostring(properties.hardwareProfile.vmSize),
            computerName = tostring(coalesce(view.computerName, properties.osProfile.computerName)),
            osName = tostring(view.osName), osVersion = tostring(view.osVersion), osType = tostring(os.osType),
            osDiskGb = toint(os.diskSizeGB), dataDisks = properties.storageProfile.dataDisks
        | order by id asc
        """;

    internal const string NetworkInterfacesQuery = """
        Resources
        | where type =~ 'microsoft.network/networkinterfaces' and isnotempty(properties.virtualMachine.id)
        | project id = tolower(id), machineId = tolower(tostring(properties.virtualMachine.id)), isPrimary = tobool(properties.primary),
            macAddress = tostring(properties.macAddress), ipConfigurations = properties.ipConfigurations
        | order by id asc
        """;

    public async Task<Inventory> ReadAsync(CancellationToken cancellationToken)
    {
        var machines = await azure.QueryAsync<AzureMachine>(MachinesQuery, cancellationToken);
        var interfaces = await azure.QueryAsync<AzureInterface>(NetworkInterfacesQuery, cancellationToken);
        return Inventory.Of(Read(machines, interfaces, options.Value.ServerType));
    }

    internal static IReadOnlyList<DiscoveredDevice> Read(IEnumerable<AzureMachine> machines, IEnumerable<AzureInterface> interfaces, string type)
    {
        var byMachine = interfaces.Where(i => i.MachineId is not null).ToLookup(i => i.MachineId!, StringComparer.Ordinal);

        // The id Azure gives a machine for life: its resource id is used again when a machine is replaced by one with the same name.
        return [.. machines.Select(m => (Machine: m, Id: IdOf(m))).DistinctBy(m => m.Id).Select(found =>
        {
            var (m, id) = found;
            var network = byMachine[m.Id].OrderByDescending(i => i.IsPrimary == true).FirstOrDefault();
            return new DiscoveredDevice
            {
                ExternalId = $"azure:{id:D}",
                TypeKey = type,
                Name = m.Name,
                HostName = Known(m.ComputerName),
                Manufacturer = "Microsoft Azure",
                Model = Known(m.Size),
                OperatingSystem = Known(m.OsName) ?? Known(m.OsType),

                // A version means nothing without the name it belongs to.
                OsVersion = Known(m.OsName) is null ? null : Known(m.OsVersion),
                IpAddress = Known(Primary(network?.IpConfigurations)?.Properties?.PrivateIPAddress),
                MacAddress = Known(network?.MacAddress),
                DiskGb = m.OsDiskGb is > 0 and var disk ? disk + (m.DataDisks ?? []).Sum(d => d.DiskSizeGB ?? 0) : null,
                IsVirtual = true,
            };
        })];
    }

    /// <summary>Leaving the machine out instead would report it as gone.</summary>
    private static Guid IdOf(AzureMachine machine) =>
        Guid.TryParse(machine.VmId, out var id) ? id : throw new InvalidDataException($"Azure gave no vmId for {machine.Id}.");

    private static AzureIpConfiguration? Primary(IReadOnlyList<AzureIpConfiguration>? configurations) =>
        configurations?.OrderByDescending(c => c.Properties?.Primary == true).FirstOrDefault();

    private static string? Known(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <param name="Id">The resource id, in lower case.</param>
/// <param name="VmId">Also in the machine's own firmware.</param>
internal sealed record AzureMachine(
    string Id, string Name, string? VmId = null, string? Size = null, string? ComputerName = null, string? OsName = null, string? OsVersion = null, string? OsType = null,
    long? OsDiskGb = null, IReadOnlyList<AzureDisk>? DataDisks = null);

internal sealed record AzureDisk(long? DiskSizeGB);

internal sealed record AzureInterface(string Id, string? MachineId, bool? IsPrimary = null, string? MacAddress = null, IReadOnlyList<AzureIpConfiguration>? IpConfigurations = null);

internal sealed record AzureIpConfiguration(AzureIpProperties? Properties);

internal sealed record AzureIpProperties(string? PrivateIPAddress, bool? Primary);
