using System.Text;
using Lextm.SharpSnmpLib;
using Noetrum.Connectors.Collector.Snmp;

namespace Noetrum.Connectors.Collector.Tests;

public sealed class SnmpFactsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static OctetString Text(string value) => new(Encoding.UTF8.GetBytes(value));

    private static OctetString Mac(string hex) => new(Convert.FromHexString(hex));

    [Fact]
    public async Task Reads_a_stack_of_switches()
    {
        var finding = await SnmpFacts.ReadAsync(new FakeAgent
        {
            ["1.3.6.1.2.1.1.1.0"] = Text("Cisco IOS Software [Cupertino], Catalyst L3 Switch Software (CAT9K_IOSXE), Version 17.9.4a, RELEASE SOFTWARE (fc3)\r\n"),
            ["1.3.6.1.2.1.1.2.0"] = new ObjectIdentifier("1.3.6.1.4.1.9.1.2494"),
            ["1.3.6.1.2.1.1.5.0"] = Text("sw-floor2.example.com"),
            ["1.3.6.1.2.1.4.1.0"] = new Integer32(1),
            ["1.3.6.1.2.1.17.1.1.0"] = Mac("001B0C0000AA"),
            ["1.3.6.1.2.1.17.1.2.0"] = new Integer32(48),
            ["1.3.6.1.2.1.47.1.1.1.1.5.1"] = new Integer32(11),
            ["1.3.6.1.2.1.47.1.1.1.1.5.2000"] = new Integer32(3),
            ["1.3.6.1.2.1.47.1.1.1.1.5.1000"] = new Integer32(3),
            ["1.3.6.1.2.1.47.1.1.1.1.11.1000"] = Text("FOC1111AAAA"),
            ["1.3.6.1.2.1.47.1.1.1.1.12.1000"] = Text("Cisco Systems Inc"),
            ["1.3.6.1.2.1.47.1.1.1.1.13.1000"] = Text("C9300-48P"),
            ["1.3.6.1.2.1.47.1.1.1.1.11.2000"] = Text("FOC2222BBBB"),
        }, Ct);
        Assert.Equal(
            new Finding
            {
                Kind = DeviceKind.NetworkDevice,
                SerialNumber = "FOC1111AAAA",
                MacAddress = "00:1B:0C:00:00:AA",
                HostName = "sw-floor2.example.com",
                Manufacturer = "Cisco Systems Inc",
                Model = "C9300-48P",
                FirmwareVersion = "17.9.4a",
                NetworkRole = "switch",
            }, finding);
    }

    [Fact]
    public async Task Takes_the_lowest_built_in_interface_and_not_a_shared_or_virtual_one()
    {
        var finding = await SnmpFacts.ReadAsync(new FakeAgent
        {
            ["1.3.6.1.2.1.1.1.0"] = Text("RouterOS CCR2004"),
            ["1.3.6.1.2.1.1.2.0"] = new ObjectIdentifier("1.3.6.1.4.1.14988.1"),
            ["1.3.6.1.2.1.4.1.0"] = new Integer32(1),
            ["1.3.6.1.2.1.2.2.1.3.1"] = new Integer32(24),
            ["1.3.6.1.2.1.2.2.1.3.2"] = new Integer32(6),
            ["1.3.6.1.2.1.2.2.1.3.3"] = new Integer32(6),
            ["1.3.6.1.2.1.2.2.1.3.4"] = new Integer32(6),
            ["1.3.6.1.2.1.2.2.1.6.1"] = Mac("000000000001"),
            ["1.3.6.1.2.1.2.2.1.6.2"] = Mac("48A98A000002"),
            ["1.3.6.1.2.1.2.2.1.6.3"] = Mac("48A98A000001"),
            ["1.3.6.1.2.1.2.2.1.6.4"] = Mac("00005E000101"),
        }, Ct);
        Assert.Equal((DeviceKind.NetworkDevice, "router", "MikroTik", "48:A9:8A:00:00:01"), (finding.Kind, finding.NetworkRole, finding.Manufacturer, finding.MacAddress));
    }

    [Theory]
    [InlineData("Linux db1 6.8.0-31-generic x86_64", "1.3.6.1.4.1.8072.3.2.10", DeviceKind.Server, null)]
    [InlineData("Fortinet FortiGate-60F", "1.3.6.1.4.1.12356.101.1.64", DeviceKind.NetworkDevice, "firewall")]
    [InlineData("BIG-IP 4200", "1.3.6.1.4.1.3375.2.1.3.4.1", DeviceKind.NetworkDevice, "load_balancer")]
    [InlineData("APC Web/SNMP Management Card", "1.3.6.1.4.1.318.1.3.27", DeviceKind.Other, null)]
    public async Task Tells_kinds_of_device_apart(string description, string objectId, object kind, string? role)
    {
        var finding = await SnmpFacts.ReadAsync(new FakeAgent { ["1.3.6.1.2.1.1.1.0"] = Text(description), ["1.3.6.1.2.1.1.2.0"] = new ObjectIdentifier(objectId) }, Ct);
        Assert.Equal(((DeviceKind)kind, role), (finding.Kind, finding.NetworkRole));
    }

    [Fact]
    public async Task Knows_a_printer_by_its_serial_number()
    {
        var finding = await SnmpFacts.ReadAsync(new FakeAgent
        {
            ["1.3.6.1.2.1.1.2.0"] = new ObjectIdentifier("1.3.6.1.4.1.11.2.3.9.1"),
            ["1.3.6.1.2.1.43.5.1.1.17.1"] = Text("CNB1234567"),
            ["1.3.6.1.2.1.25.3.2.1.3.1"] = Text("HP LaserJet M507"),
        }, Ct);
        Assert.Equal((DeviceKind.Printer, "CNB1234567", "HP", "HP LaserJet M507"), (finding.Kind, finding.SerialNumber, finding.Manufacturer, finding.Model));
    }

    [Fact]
    public async Task Survives_nonsense()
    {
        var finding = await SnmpFacts.ReadAsync(new FakeAgent
        {
            ["1.3.6.1.2.1.1.1.0"] = new Integer32(4),
            ["1.3.6.1.2.1.1.2.0"] = Text("x"),
            ["1.3.6.1.2.1.17.1.1.0"] = Text("way too long for an address"),
            ["1.3.6.1.2.1.47.1.1.1.1.5.1.2"] = new Integer32(3),
        }, Ct);
        Assert.Equal(new Finding { Kind = DeviceKind.Other }, finding);
    }

    private sealed class FakeAgent : Dictionary<string, ISnmpData>, ISnmpAgent
    {
        public Task<IReadOnlyDictionary<string, ISnmpData>> GetAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, ISnmpData>>(this.Where(v => ids.Contains(v.Key)).ToDictionary());

        public Task<IReadOnlyDictionary<string, ISnmpData>> GetColumnAsync(string id, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, ISnmpData>>(this.Where(v => v.Key.StartsWith($"{id}.", StringComparison.Ordinal)).ToDictionary(v => v.Key[(id.Length + 1)..], v => v.Value));
    }
}
