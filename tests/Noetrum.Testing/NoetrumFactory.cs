using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Application;
using Noetrum.Modules.Integrations.Web;
using Noetrum.Persistence;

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
    private const string TestCallerScheme = "TestCaller";

    private readonly Dictionary<string, string?> _settings = new(StringComparer.Ordinal)
    {
        ["Oidc:Authority"] = "https://idp.example.test/realms/noetrum",
        ["Oidc:Audience"] = "noetrum-api",
        // Not a real key: 32 bytes of 0x01.
        ["Integrations:Webhooks:SecretKey"] = "AQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQE=",
        // Port 1 refuses immediately, so nothing a developer runs locally is ever touched.
        ["ConnectionStrings:noetrum"] = "Host=127.0.0.1;Port=1;Database=unused_in_unit_tests;Timeout=2",

        // Tests drive OutboxDispatcher.DispatchBatchAsync themselves, so runs are deterministic.
        ["Outbox:Enabled"] = "false",

        // Likewise WebhookDeliveryWorker.DeliverBatchAsync.
        ["Integrations:Webhooks:Enabled"] = "false",

        // And EmailDeliveryWorker.DeliverBatchAsync.
        ["Notifications:Email:RunWorker"] = "false",

        // And SlaBreachWorker.CheckBatchAsync.
        ["Sla:RunWorker"] = "false",
        ["EmailIntake:RunWorker"] = "false",

        // And ScheduledRuleRunner.RunDueAsync.
        ["Automation:RunScheduler"] = "false",
        ["Approvals:RunReminders"] = "false",

        // And ChatSweeper.RunAsync.
        ["LiveChat:RunSweeper"] = "false",
        ["Security:GroupRoleMappings:itsm-auditors:0"] = "auditor",
        ["Security:GroupRoleMappings:itsm-agents:0"] = "agent",
        ["Security:GroupRoleMappings:itsm-team-leads:0"] = "team_lead",
        ["Security:GroupRoleMappings:itsm-change-approvers:0"] = "change_approver",
        ["Security:GroupRoleMappings:itsm-config-admins:0"] = "configuration_admin",
        ["Security:GroupRoleMappings:itsm-desk-managers:0"] = "service_desk_manager",
        ["Security:GroupRoleMappings:itsm-knowledge-managers:0"] = "knowledge_manager",
        ["Security:GroupRoleMappings:itsm-cmdb-managers:0"] = "cmdb_manager",
    };

    private readonly List<Action<IServiceCollection>> _services = [];
    private readonly List<string> _origins = [];
    private readonly List<KeyValuePair<string, string>> _networks = [];
    private readonly List<ServiceClient> _clients = [];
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

    /// <summary>Without a database: registers an integration client holding <paramref name="permissions"/> (scope All).</summary>
    public NoetrumFactory WithIntegrationClient(string clientId, params string[] permissions)
    {
        _clients.Add(new ServiceClient(clientId, clientId, permissions, null));
        return this;
    }

    /// <summary>Without a database: allows a browser origin (CORS).</summary>
    public NoetrumFactory WithAllowedOrigin(string origin)
    {
        _origins.Add(origin);
        return this;
    }

    /// <summary>Uses a real database, migrated on startup, with all modules enabled.</summary>
    public NoetrumFactory WithDatabase(string connectionString, DatabaseProvider provider = DatabaseProvider.PostgreSql)
    {
        _usesDatabase = true;
        return WithSetting("ConnectionStrings:noetrum", connectionString)
            .WithSetting("Database:Provider", provider.ToString())
            .WithSetting("Database:ApplyMigrationsOnStartup", "true");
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
                services.RemoveAll<IAccountStatusSource>();
                services.RemoveAll<IAllowListStore>();
                services.AddSingleton<IAllowListStore>(new InMemoryAllowListStore([.. _origins], [.. _networks]));
                services.RemoveAll<IServiceClientSource>();
                services.AddSingleton<IServiceClientSource>(new InMemoryServiceClientSource([.. _clients]));
            }
            else if (_origins.Count > 0 || _networks.Count > 0 || _clients.Count > 0)
            {
                throw new InvalidOperationException("With a database, add allow-list entries and integration clients through the API.");
            }

            // Test headers instead of JWTs; real API keys still go to the API key handler.
            services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { })
                .AddPolicyScheme(TestCallerScheme, "Test headers or API key", options =>
                    options.ForwardDefaultSelector = context =>
                        ApiKeyAuthentication.IsApiKeyRequest(context) || (ApiKeyAuthentication.ShouldAskForKey(context) && !context.Request.Headers.ContainsKey(TestAuthHandler.SubjectHeader))
                            ? ApiKeyAuthentication.SchemeName
                            : TestAuthHandler.SchemeName);
            services.PostConfigure<AuthenticationOptions>(options =>
            {
                options.DefaultScheme = TestCallerScheme;
                options.DefaultAuthenticateScheme = TestCallerScheme;
                options.DefaultChallengeScheme = TestCallerScheme;
            });

            foreach (var configure in _services)
            {
                configure(services);
            }
        });
    }
}
