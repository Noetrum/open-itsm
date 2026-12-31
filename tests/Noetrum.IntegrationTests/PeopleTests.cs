using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>People and groups end to end: provisioning on sign-in, IdP-linked membership, field masking and management rules.</summary>
public sealed class PeopleTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public PeopleTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = postgres.Host;
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient User(string subject, string? groups = null, string? claims = null) => new(_http!, subject, groups, claims);

    private static async Task<JsonObject> Json(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!;
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];

    private async Task<Guid> CreateGroupAsync(string key, string? externalId = null) =>
        (await Json(await Root.PostAsync("/api/v1/groups", new { key, name = key, externalId }), HttpStatusCode.Created))["id"]!.GetValue<Guid>();

    [Fact]
    public async Task First_sign_in_provisions_the_person_from_token_claims()
    {
        _postgres.SkipIfUnavailable();
        var subject = Unique("u");
        var user = User(subject, claims: "name=Grace Hopper;email=grace@example.test");

        var me = await Json(await user.GetAsync("/api/v1/people/me"), HttpStatusCode.OK);
        var again = await Json(await user.GetAsync("/api/v1/people/me"), HttpStatusCode.OK);

        Assert.Equal("Grace Hopper", me["displayName"]!.GetValue<string>());
        Assert.Equal("grace@example.test", me["email"]!.GetValue<string>());
        Assert.Equal("Person", me["kind"]!.GetValue<string>());
        Assert.Equal(me["id"]!.GetValue<Guid>(), again["id"]!.GetValue<Guid>());

        await using var command = await _postgres.CommandAsync("select cast(count(*) as bigint) from people.persons where subject = @s", Ct, ("s", subject));
        Assert.Equal(1L, await command.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task Linked_group_membership_follows_the_groups_claim()
    {
        _postgres.SkipIfUnavailable();
        var key = Unique("net");
        var group = await CreateGroupAsync(key, $"idp-{key}");
        var subject = Unique("u");

        var inGroup = await Json(await User(subject, $"idp-{key}").GetAsync("/api/v1/people/me"), HttpStatusCode.OK);
        var members = await Json(await Root.GetAsync($"/api/v1/groups/{group}"), HttpStatusCode.OK);
        var removed = await Json(await User(subject).GetAsync("/api/v1/people/me"), HttpStatusCode.OK);

        Assert.Equal([key], inGroup["groups"]!.AsArray().Select(g => g!["key"]!.GetValue<string>()));
        Assert.Equal("IdentityProvider", Assert.Single(members["members"]!.AsArray())!["source"]!.GetValue<string>());
        Assert.Empty(removed["groups"]!.AsArray());
    }

    [Fact]
    public async Task Directory_reads_need_people_read_and_hide_email()
    {
        _postgres.SkipIfUnavailable();
        var name = $"Zed {Guid.NewGuid():N}";
        await User(Unique("u"), claims: $"name={name};email=zed@example.test").GetAsync("/api/v1/people/me");

        Assert.Equal(HttpStatusCode.Forbidden, (await User("someone").GetAsync("/api/v1/people?search=zed")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await User("someone").GetAsync("/api/v1/groups")).StatusCode);

        var found = (await User("agent-1", "itsm-agents").GetJsonAsync<JsonArray>($"/api/v1/people?search={Uri.EscapeDataString(name[4..].ToUpperInvariant())}")).Single()!;
        Assert.Equal(name, found["displayName"]!.GetValue<string>());
        Assert.Null(found["email"]);

        var asRoot = (await Root.GetJsonAsync<JsonArray>($"/api/v1/people?search={Uri.EscapeDataString(name)}")).Single()!;
        Assert.Equal("zed@example.test", asRoot["email"]!.GetValue<string>());
    }

    [Fact]
    public async Task Search_wildcards_are_literal()
    {
        _postgres.SkipIfUnavailable();
        await User(Unique("u"), claims: "name=Plain Person").GetAsync("/api/v1/people/me");

        // Brackets are a wildcard to SQL Server only.
        Assert.Empty(await User("agent-1", "itsm-agents").GetJsonAsync<JsonArray>($"/api/v1/people?search={Uri.EscapeDataString("[a-z]")}"));
        var results = await User("agent-1", "itsm-agents").GetJsonAsync<JsonArray>($"/api/v1/people?search={Uri.EscapeDataString("%")}");

        Assert.Empty(results);
    }

    [Fact]
    public async Task Only_group_managers_manage_groups_and_never_their_own_membership()
    {
        _postgres.SkipIfUnavailable();
        var group = await CreateGroupAsync(Unique("team"));
        var member = await User(Unique("u")).PersonIdAsync();
        var rootId = await Root.PersonIdAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await User("cfg", "itsm-config-admins").PostAsync("/api/v1/groups", new { key = Unique("x"), name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await User("mgr", "itsm-desk-managers").PutAsync($"/api/v1/groups/{group}/members/{member}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Root.PutAsync($"/api/v1/groups/{group}/members/{rootId}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Root.PutAsync($"/api/v1/groups/{group}/members/{member}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Root.PutAsync($"/api/v1/groups/{group}/members/{member}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Root.DeleteAsync($"/api/v1/groups/{group}/members/{member}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Root.DeleteAsync($"/api/v1/groups/{group}/members/{member}")).StatusCode);

        var audit = await User("auditor-1", "itsm-auditors").GetJsonAsync<JsonObject>("/api/v1/audit?entityType=people.membership");
        Assert.Contains(audit["items"]!.AsArray(), e => e!["action"]!.GetValue<string>() == "Deleted");
    }

    [Fact]
    public async Task Duplicate_groups_conflict()
    {
        _postgres.SkipIfUnavailable();
        var key = Unique("dup");
        await CreateGroupAsync(key);

        Assert.Equal(HttpStatusCode.Conflict, (await Root.PostAsync("/api/v1/groups", new { key, name = "again" })).StatusCode);
    }

    [Fact]
    public async Task Names_of_many_people_are_read_at_once()
    {
        _postgres.SkipIfUnavailable();
        const string names = "/api/v1/people/names";
        var one = await User("names-one").PersonIdAsync();
        var two = await User("names-two").PersonIdAsync();
        var agent = User("agent-1", "itsm-agents");

        var found = await agent.GetJsonAsync<JsonArray>($"{names}?id={one}&id={two}&id={one}&id={Guid.NewGuid()}");
        Assert.Equal(new[] { one, two }.Order(), found.Select(p => p!["id"]!.GetValue<Guid>()).Order());
        Assert.All(found, p => Assert.Equal(["displayName", "id"], p!.AsObject().Select(f => f.Key).Order(StringComparer.Ordinal)));

        Assert.Equal(HttpStatusCode.Forbidden, (await User("names-one").GetAsync($"{names}?id={two}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await agent.GetAsync(names)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await agent.GetAsync($"{names}?{string.Join('&', Enumerable.Range(0, 101).Select(_ => $"id={Guid.NewGuid()}"))}")).StatusCode);
    }
}
