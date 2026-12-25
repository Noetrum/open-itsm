using System.Net;
using Noetrum.Modules.Integrations.Application;

namespace Noetrum.Modules.Integrations.Tests;

public sealed class AllowListRulesTests
{
    [Theory]
    [InlineData("https://portal.example.com", "https://portal.example.com")]
    [InlineData("  HTTPS://Portal.Example.COM/  ", "https://portal.example.com")]
    [InlineData("https://portal.example.com:443", "https://portal.example.com")]
    [InlineData("https://portal.example.com:8443", "https://portal.example.com:8443")]
    [InlineData("https://bücher.example", "https://xn--bcher-kva.example")]
    [InlineData("https://[2001:DB8::1]:8443", "https://[2001:db8::1]:8443")]
    public void Origins_are_canonicalized(string input, string expected)
    {
        Assert.True(AllowListRules.TryNormalizeOrigin(input, allowInsecureLoopback: false, out var origin, out var error), error);
        Assert.Equal(expected, origin);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("*")]
    [InlineData("https://*.example.com")]
    [InlineData("http://portal.example.com")]
    [InlineData("http://localhost:5173")]
    [InlineData("portal.example.com")]
    [InlineData("null")]
    [InlineData("ftp://portal.example.com")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://portal.example.com/app")]
    [InlineData("https://portal.example.com/?x=1")]
    [InlineData("https://portal.example.com/#top")]
    [InlineData("https://portal.example.com?")]
    [InlineData("https://user:pass@portal.example.com")]
    public void Unsafe_or_ambiguous_origins_are_rejected(string? input)
    {
        Assert.False(AllowListRules.TryNormalizeOrigin(input, allowInsecureLoopback: false, out _, out var error));
        Assert.NotEmpty(error);
    }

    [Theory]
    [InlineData("http://localhost:5173", true)]
    [InlineData("http://127.0.0.1:5173", true)]
    [InlineData("http://[::1]:5173", true)]
    [InlineData("http://portal.example.com", false)]
    [InlineData("http://localhost.example.com", false)]
    public void Http_is_only_ever_allowed_for_loopback_and_only_when_enabled(string input, bool allowed)
    {
        Assert.Equal(allowed, AllowListRules.TryNormalizeOrigin(input, allowInsecureLoopback: true, out _, out _));
        Assert.False(AllowListRules.TryNormalizeOrigin(input, allowInsecureLoopback: false, out _, out _));
    }

    [Theory]
    [InlineData("203.0.113.0/24", "203.0.113.0/24")]
    [InlineData(" 203.0.113.7 ", "203.0.113.7/32")]
    [InlineData("0.0.0.0/0", "0.0.0.0/0")]
    [InlineData("2001:DB8::/48", "2001:db8::/48")]
    [InlineData("2001:db8::1", "2001:db8::1/128")]
    [InlineData("::/0", "::/0")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7/32")]
    public void Networks_are_canonicalized(string input, string expected)
    {
        Assert.True(AllowListRules.TryNormalizeNetwork(input, out var network, out var error), error);
        Assert.Equal(expected, network.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("example.com")]
    [InlineData("203.0.113.0/33")]
    [InlineData("203.0.113.0/-1")]
    [InlineData("203.0.113.0/ 24")]
    [InlineData("203.0.113.0/24/1")]
    [InlineData("2001:db8::/129")]
    [InlineData("fe80::1%eth0")]
    [InlineData("203.0.113")]
    [InlineData("10.1/16")]
    [InlineData("010.0.0.1")]
    [InlineData("0x7f.0.0.1")]
    [InlineData("2130706433")]
    public void Invalid_networks_are_rejected(string? input)
    {
        Assert.False(AllowListRules.TryNormalizeNetwork(input, out _, out var error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void Host_bits_are_rejected_with_the_intended_network_suggested()
    {
        Assert.False(AllowListRules.TryNormalizeNetwork("203.0.113.7/24", out _, out var error));
        Assert.Contains("203.0.113.0/24", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("noetrum-integration-sample", "noetrum-integration-sample")]
    [InlineData(" 3F2504E0-4F89-11D3-9A0C-0305E82C3301 ", "3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    public void Client_ids_are_trimmed_and_guids_lowercased(string input, string expected)
    {
        Assert.True(AllowListRules.TryNormalizeClientId(input, out var clientId, out _));
        Assert.Equal(expected, clientId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("has space")]
    [InlineData("tab\there")]
    public void Invalid_client_ids_are_rejected(string? input)
    {
        Assert.False(AllowListRules.TryNormalizeClientId(input, out _, out _));
    }

    [Fact]
    public void Client_ids_longer_than_the_column_are_rejected()
    {
        Assert.False(AllowListRules.TryNormalizeClientId(new string('a', 256), out _, out _));
        Assert.True(AllowListRules.TryNormalizeClientId(new string('a', 255), out _, out _));
    }

    [Fact]
    public void Mapped_ipv4_addresses_are_unwrapped()
    {
        Assert.Equal(IPAddress.Parse("203.0.113.7"), AllowListRules.Canonical(IPAddress.Parse("::ffff:203.0.113.7")));
    }
}
