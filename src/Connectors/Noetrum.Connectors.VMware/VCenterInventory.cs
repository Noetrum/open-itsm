using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Client.Models;
using Noetrum.Connectors.Devices;

namespace Noetrum.Connectors.VMware;

/// <summary>The virtual machines and hosts in one vCenter that the account can see.</summary>
internal sealed partial class VCenterInventory(VCenterClient vCenter, IOptions<VMwareOptions> options, ILogger<VCenterInventory> logger) : IInventory
{
    internal const string MachinesPath = "api/vcenter/vm";
    internal const string HostsPath = "api/vcenter/host";

    public Task<Inventory> ReadAsync(CancellationToken cancellationToken) => vCenter.WithSessionAsync(session => ReadAsync(session, cancellationToken), cancellationToken);

    private async Task<Inventory> ReadAsync(VCenterSession session, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var devices = new List<DiscoveredDevice>();
        if (settings.IncludeHosts)
        {
            devices.AddRange((await session.GetAsync<List<VCenterHost>>(HostsPath, cancellationToken)).Select(h => ToDevice(h, settings.HostType)));
        }

        // Above 4,000 machines vCenter answers with an error, never with a shorter list.
        var machines = await session.GetAsync<List<VCenterMachine>>(MachinesPath, cancellationToken);
        var unreadable = 0;
        foreach (var machine in machines)
        {
            // Its configuration can't be read while its host is disconnected. It's still there, so it's reported with what the list says.
            var path = $"{MachinesPath}/{Uri.EscapeDataString(machine.Vm)}";
            var details = await session.TryGetAsync<VCenterMachineDetails>(path, [HttpStatusCode.NotFound, HttpStatusCode.InternalServerError, HttpStatusCode.ServiceUnavailable], cancellationToken);
            unreadable += details is null ? 1 : 0;

            // Only VMware Tools knows, and only while it runs.
            var guest = details is not null && machine.PowerState == "POWERED_ON"
                ? await session.TryGetAsync<VCenterGuest>($"{path}/guest/identity", [HttpStatusCode.NotFound, HttpStatusCode.InternalServerError, HttpStatusCode.ServiceUnavailable], cancellationToken)
                : null;
            devices.Add(ToDevice(machine, details, guest, settings.ServerType));
        }

        LogRead(logger, devices.Count - machines.Count, machines.Count, unreadable);
        return Inventory.Of(devices);
    }

    /// <summary>vCenter's id for a machine stays when it's renamed or moves to another host.</summary>
    internal static DiscoveredDevice ToDevice(VCenterMachine machine, VCenterMachineDetails? details, VCenterGuest? guest, string type) => new()
    {
        ExternalId = $"vmware:{machine.Vm}",
        TypeKey = type,
        Name = machine.Name,
        HostName = Known(guest?.HostName),
        SerialNumber = Serial(details?.Identity?.BiosUuid),
        Manufacturer = "VMware, Inc.",
        Model = "Virtual machine",
        OperatingSystem = Known(guest?.FullName?.DefaultMessage),
        IpAddress = Known(guest?.IpAddress),
        MacAddress = Known(details?.Nics?.OrderBy(n => n.Key.Length).ThenBy(n => n.Key, StringComparer.Ordinal).FirstOrDefault().Value?.MacAddress),
        CpuCores = machine.CpuCount > 0 ? machine.CpuCount : null,
        MemoryGb = machine.MemorySizeMib >= 1024 ? (long)Math.Round(machine.MemorySizeMib.Value / 1024.0) : null,
        DiskGb = details?.Disks?.Values.Sum(d => d.Capacity ?? 0) is > 0 and var bytes ? (long)Math.Round(bytes / (double)(1L << 30)) : null,
        IsVirtual = true,
    };

    private static DiscoveredDevice ToDevice(VCenterHost host, string type)
    {
        // Hosts are named by the address they were added with.
        var isAddress = IPAddress.TryParse(host.Name, out _);
        return new DiscoveredDevice
        {
            ExternalId = $"vmware:{host.Host}",
            TypeKey = type,
            Name = host.Name,
            HostName = isAddress ? null : host.Name,
            IpAddress = isAddress ? host.Name : null,
            Hypervisor = "VMware ESXi",
        };
    }

    /// <summary>The serial number the machine itself sees, so it can be matched with what's read inside it: <c>VMware-56 4d 0a ...-9b 1c ...</c>.</summary>
    internal static string? Serial(string? biosUuid)
    {
        if (!Guid.TryParse(biosUuid, out var id) || id == Guid.Empty)
        {
            return null;
        }

        var bytes = id.ToString("N").Chunk(2).Select(b => new string(b)).ToList();
        return $"VMware-{string.Join(' ', bytes.Take(8))}-{string.Join(' ', bytes.Skip(8))}";
    }

    private static string? Known(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [LoggerMessage(EventId = 541, Level = LogLevel.Information, Message = "Read {Hosts} hosts and {Machines} virtual machines from vCenter; {Unreadable} machines gave no details")]
    private static partial void LogRead(ILogger logger, int hosts, int machines, int unreadable);
}

internal sealed record VCenterMachine(string Vm, string Name, string? PowerState = null, long? CpuCount = null, long? MemorySizeMib = null);

/// <param name="Disks">By an id that is only unique in the machine.</param>
/// <param name="Nics">By an id that is only unique in the machine.</param>
internal sealed record VCenterMachineDetails(VCenterIdentity? Identity, IReadOnlyDictionary<string, VCenterDisk>? Disks, IReadOnlyDictionary<string, VCenterNic>? Nics);

internal sealed record VCenterIdentity(string? BiosUuid);

/// <param name="Capacity">In bytes.</param>
internal sealed record VCenterDisk(long? Capacity);

internal sealed record VCenterNic(string? MacAddress);

internal sealed record VCenterGuest(VCenterMessage? FullName, string? HostName, string? IpAddress);

internal sealed record VCenterMessage(string? DefaultMessage);

internal sealed record VCenterHost(string Host, string Name);
