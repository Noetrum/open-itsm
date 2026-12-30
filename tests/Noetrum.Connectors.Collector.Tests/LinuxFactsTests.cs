using System.Diagnostics;
using System.Net;
using Noetrum.Connectors.Collector.Ssh;

namespace Noetrum.Connectors.Collector.Tests;

public sealed class LinuxFactsTests
{
    private const string Answer = """
        kernel=Linux
        host=db1.example.com
        os.NAME="Ubuntu"
        os.VERSION_ID="24.04"
        machine=0123456789abcdef0123456789abcdef
        vendor=Dell Inc.
        product=PowerEdge R650
        chassis=23
        virt=none
        cores=32
        threads=64
        memory=131595252
        disk=sda disk 0 960197124096
        disk=sda1 part 0 960000000000
        disk=sdb disk 1 32000000000
        disk=zram0 disk 0 8000000000
        address=lo 127.0.0.1/8
        address=eno1 10.0.0.5/24
        address=eno2 10.0.1.5/24
        mac=eno1 b0:7b:25:00:00:01
        mac=eno2 b0:7b:25:00:00:02
        route=eno1
        serial=
        serial=7XK1234
        """;

    [Fact]
    public void Reads_a_server() => Assert.Equal(
        new Finding
        {
            Kind = DeviceKind.Server,
            SerialNumber = "7XK1234",
            MachineId = "0123456789abcdef0123456789abcdef",
            MacAddress = "b0:7b:25:00:00:02",
            HostName = "db1.example.com",
            Manufacturer = "Dell Inc.",
            Model = "PowerEdge R650",
            OperatingSystem = "Ubuntu",
            OsVersion = "24.04",
            DiskGb = 960,
            CpuCores = 32,
            MemoryGb = 126,
            IsVirtual = false,
        }, LinuxFacts.Read(Answer, IPAddress.Parse("10.0.1.5")));

    [Fact]
    public void Falls_back_to_the_default_route() =>
        Assert.Equal("b0:7b:25:00:00:01", LinuxFacts.Read(Answer, IPAddress.Parse("192.0.2.1"))!.MacAddress);

    [Theory]
    [InlineData("kernel=Linux\nchassis=10\nproduct=ThinkPad X1", DeviceKind.Computer, false)]
    [InlineData("kernel=Linux\nchassis=1\nvendor=QEMU\nproduct=Standard PC", DeviceKind.Server, true)]
    [InlineData("kernel=Linux\nchassis=3\nvirt=microsoft", DeviceKind.Server, true)]
    public void Tells_laptops_servers_and_virtual_machines_apart(string answer, object kind, bool isVirtual)
    {
        var finding = LinuxFacts.Read(answer, IPAddress.Loopback)!;
        Assert.Equal(((DeviceKind)kind, isVirtual), (finding.Kind, finding.IsVirtual));
    }

    [Theory]
    [InlineData("")]
    [InlineData("% Invalid input detected at '^' marker.")]
    [InlineData("kernel=Darwin")]
    public void Leaves_other_systems_alone(string answer) => Assert.Null(LinuxFacts.Read(answer, IPAddress.Loopback));

    [Theory]
    [InlineData("/bin/sh")]
    [InlineData("/bin/bash")]
    public async Task The_command_runs_in_a_real_shell(string shell)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && File.Exists(shell), $"Needs Linux with {shell}.");
        var ct = TestContext.Current.CancellationToken;
        using var process = Process.Start(new ProcessStartInfo(shell, ["-c", LinuxFacts.Command(useSudo: false)]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var error = process.StandardError.ReadToEndAsync(ct);
        var finding = LinuxFacts.Read(await process.StandardOutput.ReadToEndAsync(ct), IPAddress.Loopback);
        Assert.Equal(string.Empty, await error);
        Assert.NotNull(finding);
        Assert.NotNull(finding.HostName);
        Assert.True(finding.MemoryGb > 0 && finding.CpuCores > 0);
    }
}
