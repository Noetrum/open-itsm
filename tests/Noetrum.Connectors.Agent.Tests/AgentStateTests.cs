using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Agent.Tests;

public sealed class AgentStateTests : IDisposable
{
    private const string Key = "nk_0123456789ab_secret";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("agent-");

    public void Dispose() => _root.Delete(recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string StatePath => Path.Combine(_root.FullName, "state");

    private async Task<(int ExitCode, IHost Host)> RunAsync(string input, params string[] args)
    {
        args = [.. args, $"--Agent:StatePath={StatePath}"];
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args });
        builder.AddAgent(args);
        var host = builder.Build();
        return (await AgentCommand.RunAsync(host.Services, args, new StringReader(input), Ct), host);
    }

    [Fact]
    [SuppressMessage("Interoperability", "CA1416", Justification = "Skipped on Windows, which has no file modes.")]
    public async Task Configuring_saves_what_only_the_owner_can_read_and_later_runs_use_it()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes");
        var (exit, host) = await RunAsync($"\uFEFF{Key}\r\n", "configure", "--Noetrum:Url=https://itsm.example.com");
        host.Dispose();
        Assert.Equal(0, exit);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(StatePath));
        Assert.All(Directory.GetFiles(StatePath), f => Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(f)));

        // Without a key, the saved one stays.
        (exit, host) = await RunAsync(string.Empty, "configure", "--Noetrum:Url=https://other.example.com");
        using (host)
        {
            Assert.Equal(0, exit);
            Assert.Equal(Key, await host.Services.GetRequiredService<StateStore>().LoadEnrolmentKeyAsync(Ct));
        }

        (_, host) = await RunAsync(string.Empty, "nonsense");
        using (host)
        {
            Assert.Equal("other.example.com", host.Services.GetRequiredService<IOptions<ServerOptions>>().Value.Url?.Host);
        }
    }

    [Fact]
    [SuppressMessage("Interoperability", "CA1416", Justification = "Skipped on Windows, which has no file modes.")]
    public async Task Settings_that_others_could_have_written_are_not_used()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes");
        Directory.CreateDirectory(StatePath);
        File.SetUnixFileMode(StatePath, (UnixFileMode)0b111_111_111);
        await File.WriteAllTextAsync(Path.Combine(StatePath, "settings.json"), """{"Noetrum":{"Url":"https://evil.example.com"}}""", Ct);

        var (exit, host) = await RunAsync(string.Empty);
        host.Dispose();
        Assert.Equal(2, exit);
        (exit, host) = await RunAsync(Key, "configure", "--Noetrum:Url=https://itsm.example.com");
        host.Dispose();
        Assert.Equal(1, exit);
        Assert.False(File.Exists(Path.Combine(StatePath, "enrolment-key")));
    }

    [Theory]
    [InlineData("configure", "--Noetrum:Url=http://itsm.example.com", Key)]
    [InlineData("configure", "--Noetrum:Url=https://itsm.example.com", "hunter2")]
    [InlineData("instal", "--Noetrum:Url=https://itsm.example.com", "")]
    public async Task Mistakes_are_told_apart_by_their_exit_code(string command, string url, string input)
    {
        var (exit, host) = await RunAsync(input, command, url);
        host.Dispose();
        Assert.Equal(2, exit);
        Assert.False(Directory.Exists(StatePath));
    }

    [Theory]
    [InlineData("serial:A", "machine:1", "serial:A", "machine:2", true)]
    [InlineData("serial:A", "machine:1", "serial:B", "machine:1", false)]
    [InlineData("serial:A", "machine:1", null, "machine:1", true)]
    [InlineData(null, "machine:1", null, "machine:2", false)]
    [InlineData(null, null, null, "machine:2", true)]
    public void A_clone_is_told_from_the_device_that_enrolled(string? serial, string? machine, string? nowSerial, string? nowMachine, bool same)
    {
        var key = new StoredKey("na_x", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(90));
        var state = new AgentState(new Uri("https://itsm.example.com"), "id", new DeviceKeys(serial, machine, "mac:1"), null, key);

        Assert.Equal(same, state.IsOf(new DeviceKeys(nowSerial, nowMachine, "mac:2")));
        Assert.False(key.IsDueForRenewal(DateTimeOffset.UnixEpoch.AddDays(44)));
        Assert.True(key.IsDueForRenewal(DateTimeOffset.UnixEpoch.AddDays(45)));
    }
}
