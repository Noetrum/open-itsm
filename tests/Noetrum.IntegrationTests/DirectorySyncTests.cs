using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Noetrum.Client;
using Noetrum.Connectors.Entra;
using Noetrum.Testing;
using CreatedKey = Noetrum.Modules.Integrations.CreatedApiKeyDto;

namespace Noetrum.IntegrationTests;

/// <summary>People synced from a directory: the API's rules, and the Entra connector against the real API with a stand-in for Graph.</summary>
public sealed class DirectorySyncTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Url = "/api/v1/people/directory";
    private const string Tenant = "11111111-1111-1111-1111-111111111111";
    private const string Issuer = $"https://login.microsoftonline.com/{Tenant}/v2.0";

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public DirectorySyncTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString);
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    /// <summary>Someone signing in with the issuer the sync names.</summary>
    private ApiClient SignIn(string subject, string? groups = null, string name = "Token Name") => new(_http!, subject, groups, $"iss={Issuer};name={name};email=token@example.test");

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];

    private async Task<ApiClient> IntegrationAsync(params string[] permissions)
    {
        var clientId = Unique("dir");
        await IntegrationClientSetup.RegisterAsync(Root, clientId, permissions);
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        return new ApiClient(_http!, clientId, claims: $"idtyp=app;azp={clientId}");
    }

    private static object Person(string subject, string name = "Synced Name", string? manager = null, string? email = null) =>
        new { subject, isActive = true, displayName = name, email, managerSubject = manager };

    private static object Inactive(string subject) => new { subject, isActive = false };

    private static async Task<List<JsonNode>> SyncAsync(ApiClient client, params object[] people)
    {
        var response = await client.PostAsync(Url, new { issuer = Issuer, subjectClaim = "sub", people });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return [.. (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["people"]!.AsArray().Select(p => p!)];
    }

    private static string Outcome(JsonNode result) => result["outcome"]!.GetValue<string>();

    private Task<JsonObject> DetailAsync(JsonNode result) => Root.GetJsonAsync<JsonObject>($"/api/v1/people/{result["personId"]!.GetValue<Guid>()}");

    [Fact]
    public async Task Creates_updates_and_leaves_people_who_did_not_change()
    {
        _postgres.SkipIfUnavailable();
        var client = await IntegrationAsync("people.manage");
        var (boss, report) = (Unique("boss"), Unique("rep"));

        var first = await SyncAsync(client, Person(boss), Person(report, manager: boss, email: "rep@example.test"));
        var second = await SyncAsync(client, Person(boss), Person(report, "New Name", boss, "rep@example.test"));

        Assert.Equal(["Created", "Created"], first.Select(Outcome));
        Assert.Equal(["Unchanged", "Updated"], second.Select(Outcome));
        var detail = await DetailAsync(second[1]);
        Assert.Equal("New Name", detail["displayName"]!.GetValue<string>());
        Assert.Equal(first[0]["personId"]!.GetValue<Guid>(), detail["manager"]!["id"]!.GetValue<Guid>());
        Assert.True(detail["managerFromDirectory"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Signing_in_finds_the_synced_person_and_keeps_the_directorys_details()
    {
        _postgres.SkipIfUnavailable();
        var client = await IntegrationAsync("people.manage");
        var (synced, early) = (Unique("synced"), Unique("early"));
        var earlyId = await SignIn(early).PersonIdAsync();

        var results = await SyncAsync(client, Person(synced), Person(early));

        Assert.Equal(["Created", "Updated"], results.Select(Outcome));
        Assert.Equal(earlyId, results[1]["personId"]!.GetValue<Guid>());
        var me = await SignIn(synced).GetJsonAsync<JsonObject>("/api/v1/people/me");
        Assert.Equal(results[0]["personId"]!.GetValue<Guid>(), me["id"]!.GetValue<Guid>());
        Assert.Equal("Synced Name", me["displayName"]!.GetValue<string>());
    }

    [Fact]
    public async Task Deactivated_people_lose_all_access_even_from_their_tokens_groups_until_reactivated()
    {
        _postgres.SkipIfUnavailable();
        var client = await IntegrationAsync("people.manage");
        var subject = Unique("leaver");
        var agent = SignIn(subject, "itsm-agents");
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/v1/work-items")).StatusCode);

        var results = await SyncAsync(client, Inactive(subject), Inactive(Unique("nobody")));

        Assert.Equal(["Updated", "Unchanged"], results.Select(Outcome));
        Assert.Null(results[1]["personId"]);
        Assert.False((await DetailAsync(results[0]))["isActive"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/v1/work-items")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "Still here" })).StatusCode);

        await SyncAsync(client, Person(subject));
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/v1/work-items")).StatusCode);
    }

    [Fact]
    public async Task A_manager_an_administrator_chose_is_kept_until_cleared()
    {
        _postgres.SkipIfUnavailable();
        var client = await IntegrationAsync("people.manage");
        var (boss, other, report) = (Unique("boss"), Unique("other"), Unique("rep"));
        var results = await SyncAsync(client, Person(boss), Person(other), Person(report, manager: boss));
        var manager = $"/api/v1/people/{results[2]["personId"]}/manager";

        Assert.Equal(HttpStatusCode.NoContent, (await Root.PutAsync(manager, new { managerId = results[1]["personId"]!.GetValue<Guid>() })).StatusCode);
        await SyncAsync(client, Person(report, manager: boss));
        var chosen = await DetailAsync(results[2]);
        Assert.Equal(HttpStatusCode.NoContent, (await Root.PutAsync(manager, new { managerId = (Guid?)null })).StatusCode);
        await SyncAsync(client, Person(report, manager: boss));
        var restored = await DetailAsync(results[2]);
        await SyncAsync(client, Person(report));

        Assert.Equal(results[1]["personId"]!.GetValue<Guid>(), chosen["manager"]!["id"]!.GetValue<Guid>());
        Assert.False(chosen["managerFromDirectory"]!.GetValue<bool>());
        Assert.Equal(results[0]["personId"]!.GetValue<Guid>(), restored["manager"]!["id"]!.GetValue<Guid>());
        Assert.Null((await DetailAsync(results[2]))["manager"]);
    }

    [Fact]
    public async Task Bad_entries_fail_alone_and_say_why()
    {
        _postgres.SkipIfUnavailable();
        var client = await IntegrationAsync("people.manage");
        var (a, b) = (Unique("a"), Unique("b"));

        var results = await SyncAsync(client, Person(Unique("x"), manager: "missing"), Person(Unique("y"), name: " "), Person(Unique("z"), email: "nope"), Person(a), Person(b, manager: a));
        var loop = await SyncAsync(client, Person(a, manager: b));

        Assert.Equal(["Failed", "Failed", "Failed", "Created", "Created"], results.Select(Outcome));
        Assert.Equal(["managerSubject", "displayName", "email"], results.Take(3).Select(r => r["errors"]!.AsObject().Single().Key));
        Assert.Equal("Failed", Outcome(loop[0]));
        Assert.Null((await DetailAsync(results[3]))["manager"]);
    }

    [Fact]
    public async Task Refuses_people_other_claims_missing_permission_and_oversized_batches()
    {
        _postgres.SkipIfUnavailable();
        var client = await IntegrationAsync("people.manage");
        object Body(string claim, int count) => new { issuer = Issuer, subjectClaim = claim, people = Enumerable.Range(0, count).Select(i => Person($"p{i}")) };

        Assert.Equal(HttpStatusCode.Forbidden, (await Root.PostAsync(Url, Body("sub", 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Root.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await IntegrationAsync("people.read")).PostAsync(Url, Body("sub", 1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(Url, Body("oid", 1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(Url, Body("sub", 101))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(Url, Body("sub", 0))).StatusCode);
    }

    [Fact]
    public async Task Another_integration_takes_over_only_when_the_first_is_disabled()
    {
        _postgres.SkipIfUnavailable();
        var (first, second) = (await IntegrationAsync("people.manage"), await IntegrationAsync("people.manage"));
        var subject = Unique("p");
        await SyncAsync(first, Person(subject));
        Assert.Equal("Failed", Outcome((await SyncAsync(second, Inactive(subject)))[0]));
        Assert.Empty((await second.GetJsonAsync<JsonObject>(Url))["people"]!.AsArray());

        await using var connection = new Npgsql.NpgsqlConnection(_postgres.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var disable = new Npgsql.NpgsqlCommand("update people.persons set directory_source = 'no-longer-registered' where subject = @s", connection);
        disable.Parameters.AddWithValue("s", subject);
        await disable.ExecuteNonQueryAsync(Ct);

        Assert.Equal("Updated", Outcome((await SyncAsync(second, Person(subject)))[0]));
        Assert.Single((await second.GetJsonAsync<JsonObject>(Url))["people"]!.AsArray());
    }

    [Fact]
    public async Task Lists_the_integrations_people_a_page_at_a_time()
    {
        _postgres.SkipIfUnavailable();
        var client = await IntegrationAsync("people.manage");
        var subjects = Enumerable.Range(0, 3).Select(i => Unique($"p{i}")).ToArray();
        await SyncAsync(client, [.. subjects.Select(s => Person(s))]);

        var first = await client.GetJsonAsync<JsonObject>($"{Url}?limit=2");
        var last = await client.GetJsonAsync<JsonObject>($"{Url}?limit=2&after={first["next"]}");

        Assert.Equal(2, first["people"]!.AsArray().Count);
        Assert.Null(last["next"]);
        Assert.Equal(subjects.Order(), first["people"]!.AsArray().Concat(last["people"]!.AsArray()).Select(p => p!["subject"]!.GetValue<string>()).Order());
    }

    private static async Task<Guid> LinkedGroupAsync(ApiClient admin, string key, string? externalId)
    {
        var created = await admin.PostAsync("/api/v1/groups", new { key, name = key, externalId });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<Guid>();
    }

    private static async Task<string[]> MembersAsync(ApiClient admin, Guid group) =>
        [.. (await admin.GetJsonAsync<JsonObject>($"/api/v1/groups/{group}"))["members"]!.AsArray().Select(m => $"{m!["displayName"]} {m["source"]}").Order()];

    private static Task<HttpResponseMessage> SyncMembersAsync(ApiClient client, Guid group, params string[] subjects) =>
        client.PutAsync($"/api/v1/groups/{group}/directory-members", new { issuer = Issuer, subjectClaim = "sub", subjects });

    [Fact]
    public async Task Synced_members_replace_each_other_and_leave_the_administrators_alone()
    {
        _postgres.SkipIfUnavailable();
        var client = await IntegrationAsync("people.manage", "groups.manage");
        var (ann, bo, cy) = (Unique("ann"), Unique("bo"), Unique("cy"));
        var people = await SyncAsync(client, Person(ann, "Ann"), Person(bo, "Bo"), Person(cy, "Cy"));
        var group = await LinkedGroupAsync(Root, Unique("team"), Unique("idp"));
        Assert.Equal(HttpStatusCode.NoContent, (await Root.PutAsync($"/api/v1/groups/{group}/members/{people[2]["personId"]}")).StatusCode);

        var first = await (await SyncMembersAsync(client, group, ann, bo, "nobody")).Content.ReadFromJsonAsync<JsonObject>(Ct);
        Assert.Equal((2, 0, 1), (first!["added"]!.GetValue<int>(), first["removed"]!.GetValue<int>(), first["unknown"]!.GetValue<int>()));
        Assert.Equal(["Ann IdentityProvider", "Bo IdentityProvider", "Cy Manual"], await MembersAsync(Root, group));

        // Signing in without a groups claim doesn't undo the sync.
        await SignIn(ann).PersonIdAsync();
        Assert.Equal(3, (await MembersAsync(Root, group)).Length);

        Assert.Equal(HttpStatusCode.OK, (await SyncMembersAsync(client, group, bo)).StatusCode);
        Assert.Equal(["Bo IdentityProvider", "Cy Manual"], await MembersAsync(Root, group));
        Assert.Equal(HttpStatusCode.OK, (await SyncMembersAsync(client, group)).StatusCode);
        Assert.Equal(["Cy Manual"], await MembersAsync(Root, group));
    }

    [Fact]
    public async Task Only_a_linked_group_and_its_own_integration_can_sync_members()
    {
        _postgres.SkipIfUnavailable();
        var (first, second) = (await IntegrationAsync("groups.manage"), await IntegrationAsync("groups.manage"));
        var linked = await LinkedGroupAsync(Root, Unique("team"), Unique("idp"));
        var unlinked = await LinkedGroupAsync(Root, Unique("team"), null);

        Assert.Equal(HttpStatusCode.OK, (await SyncMembersAsync(first, linked)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SyncMembersAsync(second, linked)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SyncMembersAsync(first, unlinked)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SyncMembersAsync(first, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SyncMembersAsync(Root, linked)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SyncMembersAsync(await IntegrationAsync("people.manage"), linked)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await first.PutAsync($"/api/v1/groups/{linked}/directory-members", new { issuer = Issuer, subjectClaim = "oid", subjects = Array.Empty<string>() })).StatusCode);
    }

    [Fact]
    public async Task The_Entra_connector_syncs_people_managers_and_leavers()
    {
        _postgres.SkipIfUnavailable();
        // Entra identifies people by "oid", so this host reads that claim, as the installation guide says.
        using var factory = IntegrationFactory.Create(_postgres.ConnectionString!)
            .WithSetting("Security:SubjectClaimType", "oid")
            .WithSetting("Security:BootstrapAdmins:0", "root-oid");
        using var http = factory.CreateClient();
        var root = new ApiClient(http, "root", claims: "oid=root-oid");
        var clientId = Unique("entra");
        await IntegrationClientSetup.RegisterAsync(root, clientId, "people.manage", "groups.manage", "people.read");
        Assert.Equal(HttpStatusCode.Created, (await root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        var issued = await root.PostAsync($"/api/v1/integrations/clients/{clientId}/api-keys", new { name = "Entra", expiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        var key = (await issued.Content.ReadFromJsonAsync<CreatedKey>(ApiClient.Json, Ct))!.Key;
        var clientOptions = new NoetrumClientOptions { BaseUrl = factory.ClientOptions.BaseAddress, Token = _ => ValueTask.FromResult(key) };
        using var api = factory.CreateDefaultClient([.. NoetrumClientFactory.CreateHandlers(clientOptions)]);

        using var graph = new FakeGraph();
        var entra = Options.Create(new EntraOptions { TenantId = Tenant, ClientId = "app", ClientSecret = "secret" });
        var sync = new DirectorySync(
            new GraphDirectoryClient(graph, entra, TimeProvider.System, NullLogger<GraphDirectoryClient>.Instance),
            NoetrumClientFactory.Create(clientOptions, api), entra, Options.Create(new SyncOptions { Groups = true }), NullLogger<DirectorySync>.Instance);

        var (entraGroup, deletedGroup) = (Guid.NewGuid(), Guid.NewGuid());
        var team = await LinkedGroupAsync(root, Unique("team"), entraGroup.ToString());
        var orphan = await LinkedGroupAsync(root, Unique("orphan"), deletedGroup.ToString());
        await LinkedGroupAsync(root, Unique("other"), Unique("not-a-guid"));
        graph.Groups[entraGroup] = ["u5", "boss"];
        graph.Groups[deletedGroup] = ["u6"];

        // More than one batch, listed with the manager last.
        graph.Users = [.. Enumerable.Range(0, 120).Select(i => FakeGraph.User($"u{i}", "boss")), FakeGraph.User("boss", null)];
        Assert.Equal(new SyncSummary(121, 0, 0, 0, false), await sync.RunAsync(Ct));
        Assert.Equal(new SyncSummary(0, 0, 121, 0, false), await sync.RunAsync(Ct));

        var me = await new ApiClient(http, "pairwise-sub", claims: $"oid=u7;iss={Issuer}").GetJsonAsync<JsonObject>("/api/v1/people/me");
        Assert.Equal(("Name u7", "Name boss"), (me["displayName"]!.GetValue<string>(), me["manager"]!["displayName"]!.GetValue<string>()));

        Assert.Equal(["Name boss IdentityProvider", "Name u5 IdentityProvider"], await MembersAsync(root, team));
        Assert.Equal(["Name u6 IdentityProvider"], await MembersAsync(root, orphan));

        // One deleted, one disabled, and changes to both groups.
        graph.Groups[entraGroup] = ["u5"];
        graph.Groups.Remove(deletedGroup);
        graph.Users = [.. graph.Users.Skip(2), FakeGraph.User("u1", "boss", enabled: false)];
        Assert.Equal(new SyncSummary(0, 2, 119, 0, false), await sync.RunAsync(Ct));

        Assert.Equal(["Name u5 IdentityProvider"], await MembersAsync(root, team));
        Assert.Empty(await MembersAsync(root, orphan));

        // Most of the directory missing looks like a mistake, so everyone stays.
        graph.Users = [FakeGraph.User("boss", null)];
        Assert.Equal(new SyncSummary(0, 0, 1, 0, true), await sync.RunAsync(Ct));
        Assert.True((await root.GetJsonAsync<JsonObject>($"/api/v1/people/{me["id"]}"))["isActive"]!.GetValue<bool>());
    }

    private sealed class FakeGraph : HttpMessageHandler, IHttpClientFactory
    {
        public IReadOnlyList<object> Users { get; set; } = [];

        public Dictionary<Guid, string[]> Groups { get; } = [];

        public static object User(string id, string? manager, bool enabled = true) => new
        {
            id,
            displayName = $"Name {id}",
            mail = $"{id}@example.test",
            accountEnabled = enabled,
            userType = "Member",
            manager = manager is null ? null : new { id = manager },
        };

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            object body = request.Method == HttpMethod.Post ? new { access_token = "t", expires_in = 3600 } : new { value = Users };
            if (request.RequestUri!.Segments is [_, _, "groups/", var id, ..])
            {
                if (!Groups.TryGetValue(Guid.Parse(id.TrimEnd('/')), out var members))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                }

                body = new { value = members.Select(m => new { id = m }) };
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body, options: JsonSerializerOptions.Web) });
        }
    }
}
