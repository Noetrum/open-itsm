using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Collector.Tests;

public sealed class DeviceIdStoreTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("collector-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DeviceIdStore Store() => new(Options.Create(new ScanOptions { StatePath = Path.Combine(_directory, "state") }));

    [Fact]
    public async Task Remembers_devices_between_runs()
    {
        var ids = await Store().LoadAsync(Ct);
        ids.Assign([new DeviceKeys("serial:A1", null, "mac:1")], new HashSet<string>());
        ids.Shared.Add("machine:x");
        await Store().SaveAsync(ids, Ct);

        var loaded = await Store().LoadAsync(Ct);
        Assert.Equal(new DeviceKeys("serial:A1", null, "mac:1"), loaded.Devices["serial:A1"]);
        Assert.Contains("machine:x", loaded.Shared);
    }

    [Fact]
    public async Task A_damaged_file_stops_the_run()
    {
        Directory.CreateDirectory(Path.Combine(_directory, "state"));
        await File.WriteAllTextAsync(Path.Combine(_directory, "state", "devices.json"), "{\"Devices\":", Ct);
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => Store().LoadAsync(Ct));
    }
}
