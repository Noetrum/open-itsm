using System.Net;
using Noetrum.Client.Models;

namespace Noetrum.Connectors.Collector;

/// <summary>What one scan reports to Noetrum.</summary>
/// <param name="Unidentified">Addresses of devices without anything that would recognise them next time.</param>
/// <param name="Untyped">Devices found of each kind that has no type in <see cref="TypeOptions"/>.</param>
internal sealed record ScanPlan(
    IReadOnlyList<DiscoveredDevice> Devices, IReadOnlyList<string> Unidentified, IReadOnlyDictionary<DeviceKind, int> Untyped)
{
    private sealed record Device(IPAddress Address, Finding Finding, DeviceKeys Keys);

    /// <param name="found">Findings by address, in the order of the addresses.</param>
    /// <param name="ids">The devices known so far; updated with these.</param>
    /// <param name="reported">Ids Noetrum has from this collector.</param>
    public static ScanPlan Create(
        IReadOnlyList<(IPAddress Address, Finding Finding)> found, TypeOptions types, DeviceIds ids, IReadOnlySet<string> reported)
    {
        var all = found.Select(f => new Device(f.Address, f.Finding, DeviceKeys.Of(f.Finding))).ToList();
        ids.Shared.UnionWith(SharedKeys(all));
        all = [.. all.Select(d => d with { Keys = d.Keys.Without(ids.Shared) })];

        var devices = Merge([.. all.Where(d => d.Keys.All.Any())]);
        var typed = devices.Select(d => (Device: d, Kind: d.Finding.Kind ?? DeviceKind.Other)).ToLookup(d => types.For(d.Kind) is not null);
        var known = typed[true].ToList();
        var externalIds = ids.Assign([.. known.Select(d => d.Device.Keys)], reported);
        return new ScanPlan(
            [.. known.Zip(externalIds).Where(d => d.Second is not null).Select(d => ToReport(d.Second!, d.First.Device, types.For(d.First.Kind)!))],
            [.. all.Where(d => !d.Keys.All.Any()).Select(d => d.Address.ToString()), .. known.Zip(externalIds).Where(d => d.Second is null).Select(d => d.First.Device.Address.ToString())],
            typed[false].GroupBy(d => d.Kind).ToDictionary(g => g.Key, g => g.Count()));
    }

    /// <summary>Keys on devices that can't be the same one: cloned machine ids, or a chassis' serial number on each server in it.</summary>
    private static IEnumerable<string> SharedKeys(List<Device> devices)
    {
        for (var rank = 0; rank < 3; rank++)
        {
            foreach (var group in devices.Where(d => d.Keys.Ranked[rank] is not null).GroupBy(d => d.Keys.Ranked[rank]!, StringComparer.Ordinal))
            {
                var (first, others) = (group.First(), group.Skip(1));
                if (others.Any(d => d.Keys.Contradicts(first.Keys, rank) || Differ(ShortName(d.Finding.HostName), ShortName(first.Finding.HostName)) || Differ(d.Finding.Model, first.Finding.Model)))
                {
                    yield return group.Key;
                }
            }
        }
    }

    /// <summary>One device per set of keys: a router or server answers on each of its addresses. The first address is reported.</summary>
    private static List<Device> Merge(List<Device> devices)
    {
        var merged = new List<Device>();
        foreach (var device in devices)
        {
            var same = merged.Where(m => m.Keys.All.Intersect(device.Keys.All, StringComparer.Ordinal).Any()).ToList();
            var all = same.Append(device).Aggregate((a, b) => a with { Finding = a.Finding.Or(b.Finding), Keys = a.Keys.Or(b.Keys) });
            if (same.Count == 0)
            {
                merged.Add(all);
                continue;
            }

            merged[merged.IndexOf(same[0])] = all;
            merged.RemoveAll(same.Skip(1).Contains);
        }

        return merged;
    }

    private static DiscoveredDevice ToReport(string externalId, Device device, string type)
    {
        var finding = device.Finding;
        return new DiscoveredDevice
        {
            ExternalId = externalId,
            TypeKey = type,
            Name = ShortName(finding.HostName) ?? $"{finding.Manufacturer} {finding.Model} {finding.SerialNumber ?? finding.MacAddress ?? device.Address.ToString()}".Trim(),
            SerialNumber = finding.SerialNumber,
            Manufacturer = finding.Manufacturer,
            Model = finding.Model,
            HostName = finding.HostName,
            IpAddress = device.Address.ToString(),
            MacAddress = finding.MacAddress,
            OperatingSystem = finding.OperatingSystem,
            OsVersion = finding.OsVersion,
            DiskGb = finding.DiskGb,
            CpuCores = finding.CpuCores,
            MemoryGb = finding.MemoryGb,
            IsVirtual = finding.IsVirtual,
            NetworkRole = finding.NetworkRole,
            FirmwareVersion = finding.FirmwareVersion,
        };
    }

    private static bool Differ(string? one, string? other) => one is not null && other is not null && !string.Equals(one.Trim(), other.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The name without its domain; null for names that every fresh installation has.</summary>
    private static string? ShortName(string? hostName)
    {
        var name = hostName?.Trim().Split('.')[0];
        return string.IsNullOrEmpty(name) || string.Equals(name, "localhost", StringComparison.OrdinalIgnoreCase) ? null : name;
    }
}
