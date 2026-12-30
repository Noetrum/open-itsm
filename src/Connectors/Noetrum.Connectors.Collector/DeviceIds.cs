using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Collector;

/// <summary>
/// The external id of every device found before, with the keys it was recognised by. Without it, a server whose serial number can't be
/// read today would be reported as a new device, by its MAC address.
/// </summary>
/// <param name="Shared">Keys that turned out to belong to several devices, such as the machine id of cloned virtual machines.</param>
internal sealed record DeviceIds(Dictionary<string, DeviceKeys> Devices, HashSet<string> Shared)
{
    public static DeviceIds Empty => new(new(StringComparer.Ordinal), new(StringComparer.Ordinal));

    /// <summary>Finds or makes the external id of each device, and remembers it. Devices without any key get none.</summary>
    /// <param name="reported">Ids Noetrum has from this collector, in case the remembered ones were lost.</param>
    public IReadOnlyList<string?> Assign(IReadOnlyList<DeviceKeys> devices, IReadOnlySet<string> reported)
    {
        var ids = new string?[devices.Count];
        var taken = new HashSet<string>(StringComparer.Ordinal);

        // The best keys first over all devices, so a serial number isn't beaten to its item by another device's MAC address.
        for (var rank = 0; rank < 3; rank++)
        {
            var owners = Devices.Where(d => d.Value.Ranked[rank] is not null)
                .GroupBy(d => d.Value.Ranked[rank]!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            for (var i = 0; i < devices.Count; i++)
            {
                if (ids[i] is null && devices[i].Ranked[rank] is { } key && owners.TryGetValue(key, out var owner)
                    && !owner.Value.Contradicts(devices[i], rank) && taken.Add(owner.Key))
                {
                    ids[i] = owner.Key;
                }
            }
        }

        for (var i = 0; i < devices.Count; i++)
        {
            ids[i] ??= devices[i].All.FirstOrDefault(k => reported.Contains(k) && !Devices.ContainsKey(k) && taken.Add(k))
                ?? devices[i].All.FirstOrDefault(k => !Devices.ContainsKey(k) && taken.Add(k));
        }

        Remember(devices, ids);
        return ids;
    }

    private void Remember(IReadOnlyList<DeviceKeys> devices, string?[] ids)
    {
        // A key moves with the part it belongs to, such as a network card put into another server.
        var current = devices.SelectMany(d => d.All).ToHashSet(StringComparer.Ordinal);
        var before = Devices.ToDictionary(StringComparer.Ordinal);
        foreach (var (id, keys) in before)
        {
            Devices[id] = keys.Without(current);
        }

        for (var i = 0; i < devices.Count; i++)
        {
            if (ids[i] is { } id)
            {
                Devices[id] = before.TryGetValue(id, out var known) ? devices[i].Or(known.Without(current)) : devices[i];
            }
        }
    }
}

/// <summary>Keeps <see cref="DeviceIds"/> in a file in the state directory.</summary>
internal sealed class DeviceIdStore(IOptions<ScanOptions> options)
{
    private readonly string _path = Path.Combine(Path.GetFullPath(options.Value.StatePath), "devices.json");

    public async Task<DeviceIds> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
        {
            return DeviceIds.Empty;
        }

        // A damaged file stops the run: starting over could report every device again under another id.
        await using var file = File.OpenRead(_path);
        var saved = await JsonSerializer.DeserializeAsync<DeviceIds>(file, cancellationToken: cancellationToken)
            ?? throw new InvalidDataException($"{_path} is empty. Restore it, or delete it to start over.");
        return new DeviceIds(new(saved.Devices, StringComparer.Ordinal), new(saved.Shared, StringComparer.Ordinal));
    }

    public async Task SaveAsync(DeviceIds ids, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        // Written beside the file and moved over it, so a crash halfway leaves the old one whole.
        var temporary = $"{_path}.tmp";
        await File.WriteAllBytesAsync(temporary, JsonSerializer.SerializeToUtf8Bytes(ids), cancellationToken);
        File.Move(temporary, _path, overwrite: true);
    }
}
