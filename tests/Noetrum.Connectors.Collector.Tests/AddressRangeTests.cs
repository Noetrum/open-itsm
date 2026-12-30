using System.Net;

namespace Noetrum.Connectors.Collector.Tests;

public sealed class AddressRangeTests
{
    [Theory]
    [InlineData("10.0.0.0/29", "10.0.0.1", "10.0.0.6", 6)]
    [InlineData("10.0.0.4/31", "10.0.0.4", "10.0.0.5", 2)]
    [InlineData("10.0.0.7/32", "10.0.0.7", "10.0.0.7", 1)]
    [InlineData(" 10.0.0.254 - 10.0.1.1 ", "10.0.0.254", "10.0.1.1", 4)]
    [InlineData("192.0.2.9", "192.0.2.9", "192.0.2.9", 1)]
    [InlineData("255.255.255.255", "255.255.255.255", "255.255.255.255", 1)]
    [InlineData("2001:db8::/126", "2001:db8::", "2001:db8::3", 4)]
    [InlineData("ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff", "ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff", "ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff", 1)]
    public void Lists_the_addresses_of_devices(string text, string first, string last, int count)
    {
        var range = AddressRange.Parse(text)!;
        var addresses = range.Addresses().ToList();
        Assert.Equal((IPAddress.Parse(first), IPAddress.Parse(last), count), (addresses[0], addresses[^1], addresses.Count));
        Assert.Equal((UInt128)count, range.Count);
        Assert.All(addresses, a => Assert.True(range.Contains(a)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("10.0.0.5/24")]
    [InlineData("10.0.0.0/33")]
    [InlineData("10.0.0")]
    [InlineData("10.0.0.9-10.0.0.1")]
    [InlineData("10.0.0.1-2001:db8::1")]
    [InlineData("10.0.0.1-10.0.0.2-10.0.0.3")]
    [InlineData("server.example.com")]
    public void Refuses_what_it_cannot_be_sure_of(string text) => Assert.Null(AddressRange.Parse(text));

    [Fact]
    public void Contains_only_its_own_addresses()
    {
        var range = AddressRange.Parse("10.0.0.0/24")!;
        Assert.True(range.Contains(IPAddress.Parse("10.0.0.255")));
        Assert.False(range.Contains(IPAddress.Parse("10.0.1.0")));
        Assert.False(range.Contains(IPAddress.Parse("::a00:1")));
    }

    [Fact]
    public void Counts_networks_too_large_to_scan() => Assert.Equal(UInt128.MaxValue, AddressRange.Parse("::/0")!.Count);
}
