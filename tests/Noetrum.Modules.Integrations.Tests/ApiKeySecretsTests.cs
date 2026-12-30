using Noetrum.Modules.Integrations.Application;

namespace Noetrum.Modules.Integrations.Tests;

public sealed class ApiKeySecretsTests
{
    [Fact]
    public void Generated_keys_parse_back_and_match_only_their_own_hash()
    {
        var (key, prefix, hash) = ApiKeySecrets.Generate();
        var (_, _, otherHash) = ApiKeySecrets.Generate();

        Assert.True(ApiKeySecrets.TryParse(key, out var parsedPrefix, out var secret));
        Assert.Equal(prefix, parsedPrefix);
        Assert.True(ApiKeySecrets.Matches(secret, hash));
        Assert.False(ApiKeySecrets.Matches(secret, otherHash));
        Assert.Equal(32, hash.Length);
    }

    [Fact]
    public void Keys_are_unique_and_carry_256_bits_of_secret()
    {
        var keys = Enumerable.Range(0, 100).Select(_ => ApiKeySecrets.Generate()).ToList();

        Assert.Equal(100, keys.Select(k => k.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.All(keys, k => Assert.True(ApiKeySecrets.TryParse(k.Key, out _, out var secret) && Convert.FromBase64String(ToBase64(secret)).Length == 32));
    }

    [Fact]
    public void Agents_have_a_marker_of_their_own()
    {
        var (key, prefix, _) = ApiKeySecrets.Generate(ApiKeySecrets.AgentMarker);

        Assert.StartsWith($"na_{prefix}_", key, StringComparison.Ordinal);
        Assert.True(ApiKeySecrets.TryParse(key, out var parsed, out _));
        Assert.Equal(prefix, parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nk_")]
    [InlineData("eyJhbGciOiJSUzI1NiJ9.e30.sig")]
    [InlineData("nk_0123456789ab_tooshort")]
    [InlineData("nk_0123456789AB_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("nk_0123456789ab-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("xx_0123456789ab_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("nk_0123456789ab_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void Anything_not_shaped_like_a_key_is_refused(string? candidate)
    {
        Assert.False(ApiKeySecrets.TryParse(candidate, out _, out _));
    }

    private static string ToBase64(string base64Url)
    {
        var padded = base64Url.Replace('-', '+').Replace('_', '/');
        return padded + new string('=', (4 - (padded.Length % 4)) % 4);
    }
}
