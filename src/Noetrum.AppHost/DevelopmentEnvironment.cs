namespace Noetrum.AppHost;

/// <summary>
/// Local development environment: Postgres, Keycloak with the sample <c>noetrum</c> realm, Mailpit,
/// the API and the web app's Vite dev server (which proxies <c>/api</c> to the API).
/// The realm and its users are for local use only (see <c>deploy/README.md</c>).
/// </summary>
internal static class DevelopmentEnvironment
{
    // Keycloak issues tokens whose issuer is the URL the caller used, so the browser and the API
    // must both reach it at the same fixed address.
    public const int KeycloakPort = 8080;
    public const string Realm = "noetrum";

    /// <summary>The web app's address, registered as the noetrum-web client's redirect URI in the realm.</summary>
    public const int WebPort = 5173;

    /// <summary>Fixed id of the realm's <c>admin</c> user, so it can be the bootstrap System Administrator.</summary>
    public const string BootstrapAdminSubject = "2f0c7c52-8b0e-4f4e-9a53-000000000001";

    private const string KeycloakImage = "quay.io/keycloak/keycloak";
    private const string KeycloakTag = "26.8.4";
    private const string MailpitImage = "docker.io/axllent/mailpit";
    private const string MailpitTag = "v1.35.1";

    public static IDistributedApplicationBuilder AddNoetrumDevelopmentEnvironment(this IDistributedApplicationBuilder builder)
    {
        var realmDirectory = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "deploy", "keycloak"));

        var postgres = builder.AddPostgres("postgres").WithDataVolume("noetrum-postgres");
        var database = postgres.AddDatabase("noetrum");

        var keycloakAdminPassword = builder.AddParameter("keycloak-admin-password", secret: true);
        var keycloak = builder.AddContainer("keycloak", KeycloakImage, KeycloakTag)
            .WithArgs("start-dev", "--import-realm")
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", keycloakAdminPassword)
            .WithEnvironment("KC_HEALTH_ENABLED", "true")
            .WithBindMount(realmDirectory, "/opt/keycloak/data/import", isReadOnly: true)
            .WithHttpEndpoint(port: KeycloakPort, targetPort: 8080, name: "http");
        var keycloakHttp = keycloak.GetEndpoint("http");

        builder.AddContainer("mailpit", MailpitImage, MailpitTag)
            .WithHttpEndpoint(targetPort: 8025, name: "http")
            .WithEndpoint(targetPort: 1025, name: "smtp", scheme: "tcp");

        var api = builder.AddDotnetProject("api", "../Noetrum.Host/Noetrum.Host.csproj")
            .WithReference(database)
            .WaitFor(database)
            .WaitFor(keycloak)
            .WithEnvironment("Oidc__Authority", ReferenceExpression.Create($"{keycloakHttp}/realms/{Realm}"))
            .WithEnvironment("Oidc__Audience", "noetrum-api")
            .WithEnvironment("Oidc__RequireHttpsMetadata", "false")
            .WithEnvironment("Database__ApplyMigrationsOnStartup", "true")
            .WithEnvironment("ApiDocs__Enabled", "true")
            // Demo data, loaded once into an empty database: dotnet user-secrets set SampleData:Load true --project src/Noetrum.AppHost
            .WithEnvironment("SampleData__Load", builder.Configuration["SampleData:Load"] ?? "false")
            // Needed only to create webhooks: dotnet user-secrets set Integrations:Webhooks:SecretKey "$(openssl rand -base64 32)" --project src/Noetrum.AppHost
            .WithEnvironment("Integrations__Webhooks__SecretKey", builder.Configuration["Integrations:Webhooks:SecretKey"] ?? "")
            .WithEnvironment("Security__BootstrapAdmins__0", BootstrapAdminSubject)
            .WithEnvironment("Security__GroupRoleMappings__itsm-agents__0", "agent")
            .WithEnvironment("Security__GroupRoleMappings__itsm-team-leads__0", "team_lead")
            .WithEnvironment("Security__GroupRoleMappings__itsm-desk-managers__0", "service_desk_manager")
            .WithEnvironment("Security__GroupRoleMappings__itsm-config-admins__0", "configuration_admin")
            .WithEnvironment("Security__GroupRoleMappings__itsm-auditors__0", "auditor")
            .WithEnvironment("Security__GroupRoleMappings__itsm-knowledge-managers__0", "knowledge_manager")
            .WithEnvironment("Security__GroupRoleMappings__itsm-cmdb-managers__0", "cmdb_manager")
            .WithEnvironment("Security__GroupRoleMappings__itsm-change-approvers__0", "change_approver")
            .WithHttpHealthCheck("/health/ready");

        builder.AddViteApp("web", "../../web")
            .WithPnpm()
            .WithEndpoint("http", endpoint => endpoint.Port = WebPort)
            .WithEnvironment("NOETRUM_API_URL", api.GetEndpoint("http"))
            .WaitFor(api);

        return builder;
    }
}
