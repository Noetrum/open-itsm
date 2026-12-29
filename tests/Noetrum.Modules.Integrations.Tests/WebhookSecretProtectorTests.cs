using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Noetrum.Modules.Integrations.Application;

namespace Noetrum.Modules.Integrations.Tests;

public sealed class WebhookSecretProtectorTests
{
    private static readonly Guid WebhookId = Guid.Parse("0193f3a0-0000-7000-8000-000000000001");
    private static readonly string KeyA = Key(1);
    private static readonly string KeyB = Key(2);

    private static string Key(byte value) => Convert.ToBase64String(Enumerable.Repeat(value, WebhookSecretProtector.KeyBytes).ToArray());

    private static WebhookSecretProtector Create(string? key, params string[] previous) =>
        new(new FixedOptions(new IntegrationsOptions { Webhooks = { SecretKey = key, PreviousSecretKeys = previous } }));

    [Fact]
    public void Protected_secrets_open_again_and_differ_every_time()
    {
        var protector = Create(KeyA);
        var secret = WebhookSignatures.NewSecret();

        var first = protector.Protect(WebhookId, secret);
        var second = protector.Protect(WebhookId, secret);

        Assert.NotEqual(first, second);
        Assert.DoesNotContain(secret, first, StringComparison.Ordinal);
        Assert.InRange(first.Length, 1, Domain.WebhookSubscription.SecretMaxLength);
        Assert.Equal(secret, protector.Unprotect(WebhookId, first));
        Assert.Equal(secret, protector.Unprotect(WebhookId, second));
    }

    [Fact]
    public void A_value_moved_to_another_webhook_does_not_open()
    {
        var protector = Create(KeyA);
        var stored = protector.Protect(WebhookId, WebhookSignatures.NewSecret());

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(Guid.NewGuid(), stored));
    }

    [Fact]
    public void A_changed_value_does_not_open()
    {
        var protector = Create(KeyA);
        var stored = protector.Protect(WebhookId, WebhookSignatures.NewSecret());
        var payload = stored.LastIndexOf(':') + 1;
        var bytes = Convert.FromBase64String(stored[payload..]);
        bytes[^1] ^= 1;

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(WebhookId, stored[..payload] + Convert.ToBase64String(bytes)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("enc1:")]
    [InlineData("enc1:00000000:")]
    [InlineData("enc1:00000000:AAAA")]
    [InlineData("something else")]
    public void Values_in_another_format_do_not_open(string stored) =>
        Assert.ThrowsAny<Exception>(() => Create(KeyA).Unprotect(WebhookId, stored));

    [Fact]
    public void Previous_keys_still_open_values_but_are_not_current()
    {
        var stored = Create(KeyA).Protect(WebhookId, "whsec_x");
        var changed = Create(KeyB, KeyA);

        Assert.Equal("whsec_x", changed.Unprotect(WebhookId, stored));
        Assert.False(changed.IsCurrent(stored));
        Assert.True(changed.IsCurrent(changed.Protect(WebhookId, "whsec_x")));
        Assert.Throws<CryptographicException>(() => Create(KeyB).Unprotect(WebhookId, stored));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Without_a_key_nothing_is_protected_but_plain_values_still_open(string? key)
    {
        var protector = Create(key);

        Assert.False(protector.HasKey);
        Assert.Throws<InvalidOperationException>(() => protector.Protect(WebhookId, "whsec_x"));
        Assert.Equal("whsec_x", protector.Unprotect(WebhookId, "whsec_x"));
    }

    private sealed class FixedOptions(IntegrationsOptions value) : IOptionsMonitor<IntegrationsOptions>
    {
        public IntegrationsOptions CurrentValue => value;

        public IntegrationsOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<IntegrationsOptions, string?> listener) => null;
    }
}
