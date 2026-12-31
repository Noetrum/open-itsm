using System.Net;

namespace Noetrum.Connectors.Agent.Tests;

public sealed class LocalFactsTests
{
    [Fact]
    public async Task Reads_what_PowerShell_says_about_a_laptop()
    {
        // As Windows PowerShell writes it: one processor as an array, the disks in its odd form for arrays.
        var classes = WindowsQuery.Read("""
            {"Win32_OperatingSystem":[{"Caption":"Microsoft Windows 11 Pro","Version":"10.0.26100","ProductType":1}],
             "Win32_ComputerSystem":{"Manufacturer":"LENOVO","Model":"21HMS00000","DNSHostName":"PC1","Name":"PC1","Domain":"WORKGROUP","PartOfDomain":false,"TotalPhysicalMemory":34011611136},
             "Win32_BIOS":[{"SerialNumber":"PF4ABCDE"}],
             "Win32_ComputerSystemProduct":[{"UUID":"4C4C4544-0034-4A10-8056-B7C04F4B3332"}],
             "Win32_Processor":[{"NumberOfCores":10}],
             "Win32_DiskDrive":{"value":[{"InterfaceType":"SCSI","Size":512105932800},{"InterfaceType":"USB","Size":64000000000},{"InterfaceType":null,"Size":null}],"Count":3}}
            """);

        var finding = await WindowsFacts.ReadAsync(name => Task.FromResult(classes.GetValueOrDefault(name) ?? []), IPAddress.None);

        Assert.Equal(
            new Finding
            {
                Kind = DeviceKind.Computer,
                SerialNumber = "PF4ABCDE",
                MachineId = "4C4C4544-0034-4A10-8056-B7C04F4B3332",
                HostName = "PC1",
                Manufacturer = "LENOVO",
                Model = "21HMS00000",
                OperatingSystem = "Microsoft Windows 11 Pro",
                OsVersion = "10.0.26100",
                DiskGb = 512,
                CpuCores = 10,
                MemoryGb = 32,
                IsVirtual = false,
            },
            finding);
        Assert.DoesNotContain('"', WindowsQuery.Script);
    }

    [Fact]
    public void Reads_a_Mac()
    {
        var finding = MacFacts.Read("""
            kernel=Darwin
            host=Ada-MacBook
            os=macOS
            version=26.1
            model=Mac15,3
            cores=8
            memory=17179869184
            virtual=0
            serial=C02XK0AAJG5J
            machine=5F2C1A3B-0000-5000-8000-1234567890AB
            disk=500277792768
            """);

        Assert.Equal(
            new Finding
            {
                Kind = DeviceKind.Computer,
                SerialNumber = "C02XK0AAJG5J",
                MachineId = "5F2C1A3B-0000-5000-8000-1234567890AB",
                HostName = "Ada-MacBook",
                Manufacturer = "Apple",
                Model = "Mac15,3",
                OperatingSystem = "macOS",
                OsVersion = "26.1",
                DiskGb = 500,
                CpuCores = 8,
                MemoryGb = 16,
                IsVirtual = false,
            },
            finding);
        Assert.Null(MacFacts.Read("kernel=Linux"));
    }

    [Fact]
    public void Reads_what_PowerShell_says_is_installed()
    {
        var software = WindowsQuery.ReadSoftware("""
            {"Software":[{"Name":"7-Zip 24.09 (x64)","Version":"24.09","Publisher":"Igor Pavlov"},{"Name":"Old thing","Version":"","Publisher":""},{"Name":"7-Zip 24.09 (x64)","Version":"24.09","Publisher":"Igor Pavlov"}]}
            """);

        Assert.Equal([new SoftwareEntry("7-Zip 24.09 (x64)", "24.09", "Igor Pavlov"), new SoftwareEntry("Old thing", null, null)], software);
        Assert.Empty(WindowsQuery.ReadSoftware("""{"Software":[]}""")!);
        Assert.DoesNotContain('"', WindowsQuery.SoftwareScript);
    }

    [Fact]
    public void Reads_what_package_managers_say_is_installed()
    {
        Assert.Equal(
            [new SoftwareEntry("bash", "5.2.21-2ubuntu4", "Ubuntu Developers"), new SoftwareEntry("tool", "1", null)],
            SoftwareFacts.Read("a login banner\npackages=dpkg\nbash\t5.2.21-2ubuntu4\tUbuntu Developers <ubuntu-devel@lists.ubuntu.com>\ntool\t1\tada@example.com\n"));
        Assert.Equal([new SoftwareEntry("kernel", "6.12-1.el10", null)], SoftwareFacts.Read("packages=rpm\nkernel\t6.12-1.el10\t(none)\n"));
        Assert.Equal([new SoftwareEntry("musl", "1.2.5-r9", null), new SoftwareEntry("busybox", "1.37.0-r12", null)], SoftwareFacts.Read("packages=apk\nname=musl\nversion=1.2.5-r9\nname=busybox\nversion=1.37.0-r12\n"));
        Assert.Equal([new SoftwareEntry("Visual Studio Code", "1.99", null)], SoftwareFacts.Read("packages=mac\nVisual Studio Code\t1.99\t\n"));
        Assert.Null(SoftwareFacts.Read("sh: not found\n"));
    }

    [Fact]
    public void Keeps_to_one_real_network_adapter()
    {
        var address = IPAddress.Parse("192.168.1.5");
        var wired = new Adapter("eth0", "B0:7B:25:00:00:01", []);
        var wireless = new Adapter("wlan0", "B0:7B:25:00:00:02", [address]);
        var docker = new Adapter("docker0", "02:42:AC:11:00:01", []);
        var vmware = new Adapter("VMnet8", "00:50:56:C0:00:08", []);
        var network = new LocalNetwork(address, [docker, vmware, wired, wireless]);

        Assert.Equal(wireless.MacAddress, network.MacAddress(null));
        Assert.Equal(wired.MacAddress, network.MacAddress(wired.MacAddress));
        Assert.Equal(wireless.MacAddress, network.MacAddress("B0:7B:25:00:00:99"));
        Assert.Equal(wired.MacAddress, new LocalNetwork(null, [docker, wireless, wired]).MacAddress(null));
        Assert.Null(new LocalNetwork(address, [docker, vmware, new Adapter("tun0", "", [address])]).MacAddress(null));
    }
}
