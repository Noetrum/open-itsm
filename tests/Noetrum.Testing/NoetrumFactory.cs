using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Noetrum.Testing;

/// <summary>
/// Runs the real host in Production mode with header-based test authentication. Group mappings give
/// tests one IdP group per non-privileged role (e.g. <c>itsm-agents</c> → <c>agent</c>).
/// </summary>
public sealed class NoetrumFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings = new(StringComparer.Ordinal)
    {
        ["Oidc:Authority"] = "https://idp.example.test/realms/noetrum",
        ["Oidc:Audience"] = "noetrum-api",
        ["ConnectionStrings:noetrum"] = "Host=localhost;Database=unused_in_unit_tests",
        ["Security:GroupRoleMappings:itsm-auditors:0"] = "auditor",
        ["Security:GroupRoleMappings:itsm-agents:0"] = "agent",
        ["Security:GroupRoleMappings:itsm-config-admins:0"] = "configuration_admin",
        ["Security:GroupRoleMappings:itsm-desk-managers:0"] = "service_desk_manager",
    };

    public NoetrumFactory WithSetting(string key, string? value)
    {
        _settings[key] = value;
        return this;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(_settings));
        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            services.PostConfigure<AuthenticationOptions>(options =>
            {
                options.DefaultScheme = TestAuthHandler.SchemeName;
                options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
            });
        });
    }
}
