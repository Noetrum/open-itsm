using System.Net;

namespace Noetrum.Connectors.Collector.Tests;

public sealed class ScanPlanTests
{
    private const string MachineA = "0123456789abcdef0123456789abcdef";
    private readonly DeviceIds _ids = DeviceIds.Empty;

    private static Finding Server(string host, string? serial = null, string? mac = null, string? machine = null) =>
        new() { Kind = DeviceKind.Server, HostName = host, SerialNumber = serial, MacAddress = mac, MachineId = machine };

    private ScanPlan Plan(params (string Address, Finding Finding)[] found) => Plan([], found);

    private ScanPlan Plan(string[] reported, params (string Address, Finding Finding)[] found) =>
        ScanPlan.Create([.. found.Select(f => (IPAddress.Parse(f.Address), f.Finding))], new TypeOptions(), _ids, reported.ToHashSet());

    [Fact]
    public void A_device_with_several_addresses_is_reported_once()
    {
        var plan = Plan(
            ("10.0.0.1", Server("core.example.com", "FOC1234", "00:1B:0C:00:00:01")),
            ("10.0.0.2", Server("other", "FOC9999", "00:1B:0C:00:00:09")),
            ("10.0.1.1", Server("core", mac: "00:1B:0C:00:00:01")));
        Assert.Equal([("serial:FOC1234", "10.0.0.1", "core"), ("serial:FOC9999", "10.0.0.2", "other")], plan.Devices.Select(d => (d.ExternalId, d.IpAddress, d.Name)));
        Assert.Equal("core.example.com", plan.Devices[0].HostName);
    }

    [Fact]
    public void A_device_keeps_its_id_when_less_or_more_is_learned_about_it()
    {
        Assert.Equal("serial:ABC1234", Assert.Single(Plan(("10.0.0.1", Server("a", "abc1234", "00:1B:0C:00:00:01"))).Devices).ExternalId);
        Assert.Equal("serial:ABC1234", Assert.Single(Plan(("10.0.0.7", Server("a", mac: "00-1b-0c-00-00-01"))).Devices).ExternalId);

        Assert.Equal("mac:001B0C000002", Assert.Single(Plan(("10.0.0.2", Server("b", mac: "00:1B:0C:00:00:02"))).Devices).ExternalId);
        Assert.Equal("mac:001B0C000002", Assert.Single(Plan(("10.0.0.2", Server("b", "XYZ1234", "00:1B:0C:00:00:02"))).Devices).ExternalId);
        Assert.Equal("mac:001B0C000002", Assert.Single(Plan(("10.0.0.2", Server("b", "XYZ1234", "00:1B:0C:00:00:77"))).Devices).ExternalId);
    }

    [Fact]
    public void Another_device_does_not_take_over_an_id()
    {
        Plan(("10.0.0.1", Server("a", "AAA1234", "00:1B:0C:00:00:01")));

        // The network card moved to a new server, while the old one has another.
        var plan = Plan(("10.0.0.1", Server("b", "BBB1234", "00:1B:0C:00:00:01")), ("10.0.0.2", Server("a", "AAA1234", "00:1B:0C:00:00:05")));
        Assert.Equal(["serial:BBB1234", "serial:AAA1234"], plan.Devices.Select(d => d.ExternalId));
        Assert.Equal("serial:BBB1234", Assert.Single(Plan(("10.0.0.1", Server("b", mac: "00:1B:0C:00:00:01"))).Devices).ExternalId);
    }

    [Fact]
    public void Cloned_machines_are_told_apart_and_stay_so()
    {
        var clones = Plan(("10.0.0.1", Server("web1", machine: MachineA, mac: "52:54:00:00:00:01")), ("10.0.0.2", Server("web2", machine: MachineA, mac: "52:54:00:00:00:02")));
        Assert.Equal(["mac:525400000001", "mac:525400000002"], clones.Devices.Select(d => d.ExternalId));
        Assert.Equal("mac:525400000002", Assert.Single(Plan(("10.0.0.2", Server("web2", machine: MachineA, mac: "52:54:00:00:00:02"))).Devices).ExternalId);
    }

    [Fact]
    public void A_clone_found_later_leaves_the_first_one_its_id()
    {
        var first = Assert.Single(Plan(("10.0.0.1", Server("web1", machine: MachineA, mac: "52:54:00:00:00:01"))).Devices).ExternalId;
        Assert.StartsWith("machine:", first, StringComparison.Ordinal);
        Assert.DoesNotContain(MachineA, first, StringComparison.Ordinal);
        var both = Plan(("10.0.0.1", Server("web1", machine: MachineA, mac: "52:54:00:00:00:01")), ("10.0.0.2", Server("web2", machine: MachineA, mac: "52:54:00:00:00:02")));
        Assert.Equal([first, "mac:525400000002"], both.Devices.Select(d => d.ExternalId));
    }

    [Fact]
    public void Ids_Noetrum_has_are_used_when_the_state_was_lost() =>
        Assert.Equal("mac:001B0C000001", Assert.Single(Plan(["mac:001B0C000001"], ("10.0.0.1", Server("a", "AAA1234", "00:1B:0C:00:00:01"))).Devices).ExternalId);

    [Theory]
    [InlineData("To be filled by O.E.M.", null)]
    [InlineData(null, "00:00:5E:00:01:0A")]
    [InlineData(null, "02:42:AC:11:00:02")]
    [InlineData("0000000", "00:00:00:00:00:00")]
    public void Devices_nothing_identifies_are_skipped(string? serial, string? mac)
    {
        var plan = Plan(("10.0.0.1", Server("a", serial, mac)));
        Assert.Empty(plan.Devices);
        Assert.Equal(["10.0.0.1"], plan.Unidentified);
    }

    [Fact]
    public void Kinds_without_a_type_are_skipped()
    {
        var plan = Plan(("10.0.0.1", new Finding { Kind = DeviceKind.Printer, SerialNumber = "PRN1234" }), ("10.0.0.2", new Finding { Kind = DeviceKind.Computer, SerialNumber = "LAP1234", Model = "X1" }));
        Assert.Equal(("computer", "X1 LAP1234"), (Assert.Single(plan.Devices).TypeKey, plan.Devices[0].Name));
        Assert.Equal(1, plan.Untyped[DeviceKind.Printer]);
        Assert.Empty(plan.Unidentified);
    }

    [Fact]
    public void Long_serial_numbers_fit_in_an_id()
    {
        var id = Assert.Single(Plan(("10.0.0.1", Server("a", string.Concat(Enumerable.Repeat("é/ü", 30))))).Devices).ExternalId!;
        Assert.InRange(id.Length, 1, 200);
    }
}
