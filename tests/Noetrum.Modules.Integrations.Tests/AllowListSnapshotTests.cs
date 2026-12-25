using System.Net;
using Noetrum.Modules.Integrations.Application;

namespace Noetrum.Modules.Integrations.Tests;

public sealed class AllowListSnapshotTests
{
    private static readonly AllowListSnapshot Snapshot = new(
        ["https://portal.example.com"],
        [
            KeyValuePair.Create("sync-job", IPNetwork.Parse("203.0.113.0/24")),
            KeyValuePair.Create("sync-job", IPNetwork.Parse("2001:db8::/48")),
            KeyValuePair.Create("3f2504e0-4f89-11d3-9a0c-0305e82c3301", IPNetwork.Parse("198.51.100.7/32")),
            KeyValuePair.Create("anywhere", IPNetwork.Parse("0.0.0.0/0")),
        ]);

    [Theory]
    [InlineData("203.0.113.1", true)]
    [InlineData("203.0.113.255", true)]
    [InlineData("::ffff:203.0.113.9", true)]
    [InlineData("2001:db8:0:1::5", true)]
    [InlineData("203.0.114.1", false)]
    [InlineData("2001:db9::1", false)]
    [InlineData("127.0.0.1", false)]
    public void Clients_are_allowed_only_from_their_networks(string address, bool allowed)
    {
        Assert.Equal(allowed, Snapshot.IsClientAllowed("sync-job", IPAddress.Parse(address)));
    }

    [Fact]
    public void Clients_without_networks_are_denied_everywhere()
    {
        Assert.False(Snapshot.IsClientAllowed("unknown-client", IPAddress.Parse("203.0.113.1")));
        Assert.False(AllowListSnapshot.Empty.IsClientAllowed("sync-job", IPAddress.Loopback));
    }

    [Fact]
    public void Client_ids_match_exactly_except_guid_casing()
    {
        Assert.False(Snapshot.IsClientAllowed("Sync-Job", IPAddress.Parse("203.0.113.1")));
        Assert.True(Snapshot.IsClientAllowed("3F2504E0-4F89-11D3-9A0C-0305E82C3301", IPAddress.Parse("198.51.100.7")));
    }

    [Fact]
    public void An_ipv4_any_range_does_not_open_ipv6()
    {
        Assert.True(Snapshot.IsClientAllowed("anywhere", IPAddress.Parse("192.0.2.1")));
        Assert.False(Snapshot.IsClientAllowed("anywhere", IPAddress.Parse("2001:db8::1")));
    }

    [Theory]
    [InlineData("https://portal.example.com", true)]
    [InlineData("https://portal.example.com:443", false)]
    [InlineData("https://PORTAL.example.com", false)]
    [InlineData("https://evil.example.com", false)]
    [InlineData("null", false)]
    public void Origins_match_exactly(string origin, bool allowed)
    {
        Assert.Equal(allowed, Snapshot.IsOriginAllowed(origin));
    }
}
