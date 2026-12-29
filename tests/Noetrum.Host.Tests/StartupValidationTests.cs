using Microsoft.Extensions.Options;

using Noetrum.Testing;

namespace Noetrum.Host.Tests;

public sealed class StartupValidationTests
{
    [Theory]
    [InlineData("Oidc:Authority", "")]
    [InlineData("Oidc:Authority", "http://idp.example.test/realms/noetrum")]
    [InlineData("Oidc:Audience", "")]
    [InlineData("Security:GroupRoleMappings:it-admins:0", "system_administrator")]
    [InlineData("Security:GroupRoleMappings:it-admins:0", "no_such_role")]
    [InlineData("WebApp:OidcAuthority", "ftp://idp.example.test/realms/noetrum")]
    [InlineData("WebApp:OidcClientId", "")]
    [InlineData("WebApp:DocsBaseUrl", "javascript:alert(1)")]
    [InlineData("WebApp:DocsBaseUrl", "/docs")]
    [InlineData("SampleData:Load", "true")]
    [InlineData("ForwardedHeaders:TrustedProxies:0", "proxy.internal")]
    [InlineData("ForwardedHeaders:ForwardLimit", "0")]
    [InlineData("Integrations:AllowListRefreshInterval", "00:00:00")]
    [InlineData("Integrations:AllowListRefreshInterval", "01:00:00")]
    [InlineData("Integrations:Webhooks:SecretKey", null)]
    [InlineData("Integrations:Webhooks:SecretKey", "")]
    [InlineData("Integrations:Webhooks:SecretKey", "not base64!")]
    [InlineData("Integrations:Webhooks:SecretKey", "c2hvcnQ=")]
    [InlineData("Integrations:Webhooks:PreviousSecretKeys:0", "c2hvcnQ=")]
    public void Insecure_or_invalid_configuration_stops_startup(string key, string? value)
    {
        using var factory = new NoetrumFactory().WithSetting(key, value);

        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }
}
