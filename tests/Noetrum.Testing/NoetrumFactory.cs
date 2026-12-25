using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Application;

namespace Noetrum.Testing;

/// <summary>
/// Runs the real host in Production mode with header-based test authentication. Group mappings give
/// tests one IdP group per non-privileged role (e.g. <c>itsm-agents</c> → <c>agent</c>).
/// Without <see cref="WithDatabase"/>, database-backed role assignments are switched off so
/// permission checks work from claims alone; endpoints that read the database will fail. Allow lists
/// then come from <see cref="WithAllowedNetwork"/> and <see cref="WithAllowedOrigin"/>.
/// Requests come from 127.0.0.1 unless they send <c>X-Test-Remote-IP</c>.
/// </summary>
public sealed class NoetrumFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings = new(StringComparer.Ordinal)
    {
        ["Oidc:Authority"] = "https://idp.example.test/realms/noetrum",
        ["Oidc:Audience"] = "noetrum-api",
        // Port 1 refuses immediately, so nothing a developer runs locally is ever touched.
        ["ConnectionStrings:noetrum"] = "Host=127.0.0.1;Port=1;Database=unused_in_unit_tests;Timeout=2",

        // Tests drive OutboxDispatcher.DispatchBatchAsync themselves, so runs are deterministic.
        ["Outbox:Enabled"] = "false",
        ["Security:GroupRoleMappings:itsm-auditors:0"] = "auditor",
        ["Security:GroupRoleMappings:itsm-agents:0"] = "agent",
        ["Security:GroupRoleMappings:itsm-config-admins:0"] = "configuration_admin",
        ["Security:GroupRoleMappings:itsm-desk-managers:0"] = "service_desk_manager",
    };

    private readonly List<Action<IServiceCollection>> _services = [];
    private readonly List<string> _origins = [];
    private readonly List<KeyValuePair<string, string>> _networks = [];
    private bool _usesDatabase;

    /// <summary>Extra service registrations applied after the host's (e.g. test outbox handlers).</summary>
    public NoetrumFactory WithServices(Action<IServiceCollection> configure)
    {
        _services.Add(configure);
        return this;
    }

    public NoetrumFactory WithSetting(string key, string? value)
    {
        _settings[key] = value;
        return this;
    }

    /// <summary>Without a database: lets a service principal (by client id) call from <paramref name="network"/> (CIDR).</summary>
    public NoetrumFactory WithAllowedNetwork(string clientId, string network)
    {
        _networks.Add(KeyValuePair.Create(clientId, network));
        return this;
    }

    /// <summary>Without a database: allows a browser origin (CORS).</summary>
    public NoetrumFactory WithAllowedOrigin(string origin)
    {
        _origins.Add(origin);
        return this;
    }

    /// <summary>Uses a real database, migrated on startup, with all modules enabled.</summary>
    public NoetrumFactory WithDatabase(string connectionString)
    {
        _usesDatabase = true;
        return WithSetting("ConnectionStrings:noetrum", connectionString).WithSetting("Database:ApplyMigrationsOnStartup", "true");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(_settings));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IStartupFilter, TestRemoteAddressStartupFilter>();
            if (!_usesDatabase)
            {
                services.RemoveAll<IRoleAssignmentSource>();
                services.RemoveAll<IAllowListStore>();
                services.AddSingleton<IAllowListStore>(new InMemoryAllowListStore([.. _origins], [.. _networks]));
            }
            else if (_origins.Count > 0 || _networks.Count > 0)
            {
                throw new InvalidOperationException("With a database, add allow-list entries through the API.");
            }

            services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            services.PostConfigure<AuthenticationOptions>(options =>
            {
                options.DefaultScheme = TestAuthHandler.SchemeName;
                options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
            });

            foreach (var configure in _services)
            {
                configure(services);
            }
        });
    }
}
