using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Noetrum.Authorization;

namespace Noetrum.Host.Tests;

/// <summary>
/// Keeps the sample Keycloak realm, docker-compose file and Aspire AppHost consistent with each other
/// and with least privilege: group mappings only grant non-privileged built-in roles.
/// </summary>
public sealed partial class DeploymentConfigurationTests
{
    private static readonly string Root = RepositoryPaths.Root;
    private static readonly JsonObject Realm = JsonNode.Parse(File.ReadAllText(Path.Combine(Root, "deploy", "keycloak", "noetrum-realm.json")))!.AsObject();
    private static readonly string Compose = File.ReadAllText(Path.Combine(Root, "deploy", "docker-compose.yml"));
    private static readonly string AppHost = File.ReadAllText(Path.Combine(Root, "src", "Noetrum.AppHost", "DevelopmentEnvironment.cs"));

    public static TheoryData<string> Sources => new() { "compose", "apphost" };

    [Theory]
    [MemberData(nameof(Sources))]
    public void Bootstrap_admin_is_the_realm_admin_user(string source)
    {
        var adminId = Realm["users"]!.AsArray().Single(u => u!["username"]!.GetValue<string>() == "admin")!["id"]!.GetValue<string>();

        var configured = source == "compose"
            ? ComposeBootstrapAdmin().Match(Compose).Groups[1].Value
            : AppHostBootstrapAdmin().Match(AppHost).Groups[1].Value;

        Assert.Equal(adminId, configured);
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public void Group_mappings_use_realm_groups_and_only_non_privileged_roles(string source)
    {
        var realmGroups = Realm["groups"]!.AsArray().Select(g => g!["name"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        var mappings = (source == "compose" ? ComposeGroupMapping().Matches(Compose) : AppHostGroupMapping().Matches(AppHost))
            .Select(m => (Group: m.Groups[1].Value, Role: m.Groups[2].Value))
            .ToList();

        Assert.NotEmpty(mappings);
        Assert.All(mappings, mapping =>
        {
            Assert.Contains(mapping.Group, realmGroups);
            Assert.True(BuiltInRoles.TryGet(mapping.Role, out var role), $"Unknown role '{mapping.Role}'.");
            Assert.False(role.IsPrivileged, $"Group '{mapping.Group}' maps to privileged role '{mapping.Role}'.");
        });
    }

    [Fact]
    public void Compose_and_apphost_map_the_same_groups()
    {
        static IEnumerable<string> Pairs(MatchCollection matches) => matches.Select(m => $"{m.Groups[1].Value}={m.Groups[2].Value}").Order(StringComparer.Ordinal);

        Assert.Equal(Pairs(ComposeGroupMapping().Matches(Compose)), Pairs(AppHostGroupMapping().Matches(AppHost)));
    }

    [Fact]
    public void Web_client_is_public_with_pkce_and_issues_api_tokens_with_groups()
    {
        var web = Client("noetrum-web");

        Assert.True(web["publicClient"]!.GetValue<bool>());
        Assert.False(web["implicitFlowEnabled"]!.GetValue<bool>());
        Assert.False(web["directAccessGrantsEnabled"]!.GetValue<bool>());
        Assert.Equal("S256", web["attributes"]!["pkce.code.challenge.method"]!.GetValue<string>());
        Assert.All(web["redirectUris"]!.AsArray(), uri => Assert.StartsWith("http://localhost:", uri!.GetValue<string>(), StringComparison.Ordinal));
        AssertMapper(web, "oidc-audience-mapper", "included.client.audience", "noetrum-api");
        AssertMapper(web, "oidc-group-membership-mapper", "claim.name", "groups");
    }

    /// <summary>
    /// The app signs in from two origins: the Vite dev server (AppHost) and the API serving the built app
    /// (docker-compose). The realm allows exactly those, and nothing else.
    /// </summary>
    [Fact]
    public void Web_redirects_match_the_dev_server_and_compose_origins()
    {
        var devPort = AppHostWebPort().Match(AppHost).Groups[1].Value;
        var composePort = ComposeApiPort().Match(Compose).Groups[1].Value;
        var web = Client("noetrum-web");
        string[] origins = [$"http://localhost:{devPort}", $"http://localhost:{composePort}"];

        Assert.NotEmpty(devPort);
        Assert.NotEmpty(composePort);
        Assert.Equal(origins.Select(o => o + "/*"), web["redirectUris"]!.AsArray().Select(u => u!.GetValue<string>()));
        Assert.Equal(origins, web["webOrigins"]!.AsArray().Select(o => o!.GetValue<string>()));
        Assert.Equal(string.Join("##", origins.Select(o => o + "/*")), web["attributes"]!["post.logout.redirect.uris"]!.GetValue<string>());
    }

    [Fact]
    public void Compose_gives_the_web_app_the_browser_facing_authority()
    {
        Assert.Matches(@"WebApp__OidcAuthority:\s*http://localhost:8080/realms/noetrum\b", Compose);
    }

    [Fact]
    public void Integration_sample_is_marked_as_a_service_principal()
    {
        var sample = Client("noetrum-integration-sample");

        Assert.True(sample["serviceAccountsEnabled"]!.GetValue<bool>());
        Assert.False(sample["standardFlowEnabled"]!.GetValue<bool>());
        Assert.Null(sample["secret"]);
        AssertMapper(sample, "oidc-hardcoded-claim-mapper", "claim.value", "app");
    }

    [Fact]
    public void Realm_disallows_self_registration()
    {
        Assert.False(Realm["registrationAllowed"]!.GetValue<bool>());
        Assert.True(Realm["bruteForceProtected"]!.GetValue<bool>());
    }

    [Fact]
    public void Compose_publishes_ports_on_loopback_only()
    {
        var ports = ComposePort().Matches(Compose).Select(m => m.Groups[1].Value).ToList();

        Assert.NotEmpty(ports);
        Assert.All(ports, port => Assert.StartsWith("127.0.0.1:", port, StringComparison.Ordinal));
    }

    private static JsonObject Client(string clientId) =>
        Realm["clients"]!.AsArray().Single(c => c!["clientId"]!.GetValue<string>() == clientId)!.AsObject();

    private static void AssertMapper(JsonObject client, string mapperType, string configKey, string value) =>
        Assert.Contains(client["protocolMappers"]!.AsArray(), m =>
            m!["protocolMapper"]!.GetValue<string>() == mapperType && m["config"]![configKey]?.GetValue<string>() == value);

    [GeneratedRegex(@"Security__BootstrapAdmins__0:\s*(\S+)")]
    private static partial Regex ComposeBootstrapAdmin();

    [GeneratedRegex(@"BootstrapAdminSubject\s*=\s*""([^""]+)""")]
    private static partial Regex AppHostBootstrapAdmin();

    [GeneratedRegex(@"Security__GroupRoleMappings__([\w-]+)__0:\s*(\w+)")]
    private static partial Regex ComposeGroupMapping();

    [GeneratedRegex(@"""Security__GroupRoleMappings__([\w-]+)__0"",\s*""(\w+)""")]
    private static partial Regex AppHostGroupMapping();

    // The host port published by the "api" service (the first port mapping after "  api:").
    [GeneratedRegex(@"^  api:\s*$[\s\S]*?^\s*-\s*""127\.0\.0\.1:(\d+):8080""", RegexOptions.Multiline)]
    private static partial Regex ComposeApiPort();

    [GeneratedRegex(@"WebPort\s*=\s*(\d+);")]
    private static partial Regex AppHostWebPort();

    [GeneratedRegex(@"^\s*-\s*""([^""]+)""\s*$", RegexOptions.Multiline)]
    private static partial Regex ComposePort();
}
