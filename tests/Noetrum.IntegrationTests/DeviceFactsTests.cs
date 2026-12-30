using Noetrum.Modules.Cmdb.Application;

namespace Noetrum.IntegrationTests;

/// <summary>What devices say about themselves, cleaned before it reaches identification rules. Needs no database.</summary>
public sealed class DeviceFactsTests
{
    private static DiscoveredDevice Device => new("d-1", "server");

    [Theory]
    [InlineData(" abc-1234 ", "ABC-1234")]
    [InlineData("To be filled by O.E.M.", null)]
    [InlineData("Default string", null)]
    [InlineData("0000000", null)]
    [InlineData("n/a", null)]
    [InlineData("", null)]
    public void Serial_numbers_that_identify_nothing_are_dropped(string sent, string? expected) =>
        Assert.Equal(expected, (string?)DeviceFacts.Read(Device with { SerialNumber = sent }).Fields["serial_number"]);

    [Fact]
    public void A_serial_number_too_long_to_store_is_dropped_rather_than_cut() =>
        Assert.Empty(DeviceFacts.Read(Device with { SerialNumber = string.Concat(Enumerable.Repeat("AB12", 26)) }).Fields);

    [Theory]
    [InlineData("00-15-5d-01-02-0a", "00:15:5D:01:02:0A")]
    [InlineData("0015.5d01.020a", "00:15:5D:01:02:0A")]
    [InlineData("00155D01020A", "00:15:5D:01:02:0A")]
    [InlineData("00:00:00:00:00:00", null)]
    [InlineData("ff:ff:ff:ff:ff:ff", null)]
    public void Mac_addresses_get_one_notation(string sent, string? expected)
    {
        var (fields, errors) = DeviceFacts.Read(Device with { MacAddress = sent });
        Assert.Empty(errors);
        Assert.Equal(expected, (string?)fields["mac_address"]);
    }

    [Theory]
    [InlineData("10.1.2.3", "10.1.2.3")]
    [InlineData("::ffff:10.1.2.3", "10.1.2.3")]
    [InlineData("2001:DB8::1%4", "2001:db8::1")]
    [InlineData("127.0.0.1", null)]
    [InlineData("169.254.3.4", null)]
    [InlineData("fe80::1%eth0", null)]
    [InlineData("0.0.0.0", null)]
    public void Addresses_that_mean_something_only_on_the_device_are_dropped(string sent, string? expected)
    {
        var (fields, errors) = DeviceFacts.Read(Device with { IpAddress = sent });
        Assert.Empty(errors);
        Assert.Equal(expected, (string?)fields["ip_address"]);
    }

    [Fact]
    public void Malformed_values_are_errors()
    {
        var (_, errors) = DeviceFacts.Read(Device with { IpAddress = "10.1", MacAddress = "00:15", DiskGb = -1 });
        Assert.Equal(["diskGb", "ipAddress", "macAddress"], errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Text_is_cut_to_the_field_without_breaking_a_character()
    {
        var model = new string('m', 99) + "😀";
        Assert.Equal(new string('m', 99), (string?)DeviceFacts.Read(Device with { Model = model }).Fields["model"]);
    }
}
