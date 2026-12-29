using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.Access;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Database-backed roles end to end: custom roles, assignments to people and IdP-linked groups, and the guardrails.</summary>
public sealed class AccessTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public AccessTests(PostgresFixture postgres)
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

    private ApiClient User(string subject, string? groups = null) => new(_http!, subject, groups);

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..24];

    private static async Task<MeResponse> MeAsync(ApiClient client) => await client.GetJsonAsync<MeResponse>("/api/v1/me");

    private static async Task<Guid> AssignAsync(ApiClient by, object request)
    {
        var response = await by.PostAsync("/api/v1/role-assignments", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RoleAssignmentDto>(ApiClient.Json, Ct))!.Id;
    }

    [Fact]
    public async Task Roles_list_includes_built_in_and_custom_roles()
    {
        _postgres.SkipIfUnavailable();
        var key = Unique("lite");
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/roles", new { key, name = "Lite agent", cloneFrom = "agent" })).StatusCode);

        var roles = await User("auditor-1", "itsm-auditors").GetJsonAsync<List<RoleDto>>("/api/v1/roles");

        Assert.Contains(roles, r => r.Key == "system_administrator" && r.IsPrivileged && r.IsBuiltIn);
        Assert.Contains(roles, r => r.Key == key && !r.IsBuiltIn && !r.IsPrivileged);
    }

    [Fact]
    public async Task Assigned_custom_role_grants_access_until_revoked()
    {
        _postgres.SkipIfUnavailable();
        var key = Unique("readers");
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/roles", new
        {
            key,
            name = "Ticket readers",
            grants = new[] { new { permission = "workitems.read", scope = "All" } },
        })).StatusCode);

        var reader = User(Unique("u"));
        var person = await reader.PersonIdAsync();
        Assert.DoesNotContain(key, (await MeAsync(reader)).Roles);

        var assignment = await AssignAsync(Root, new { roleKey = key, personId = person, reason = "pilot" });
        var me = await MeAsync(reader);
        Assert.Contains(key, me.Roles);
        Assert.Contains(me.Permissions, p => p.Permission == "workitems.read" && p.Scopes.Contains("All"));

        Assert.Equal(HttpStatusCode.NoContent, (await Root.DeleteAsync($"/api/v1/role-assignments/{assignment}")).StatusCode);
        Assert.DoesNotContain(key, (await MeAsync(reader)).Roles);
    }

    [Fact]
    public async Task Role_assigned_to_an_idp_linked_group_follows_membership()
    {
        _postgres.SkipIfUnavailable();
        var groupKey = Unique("cab").Replace('_', '-');
        var group = (await (await Root.PostAsync("/api/v1/groups", new { key = groupKey, name = "CAB", externalId = $"idp-{groupKey}" }))
            .Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<Guid>();
        await AssignAsync(Root, new { roleKey = "knowledge_manager", groupId = group });

        var subject = Unique("u");
        Assert.Contains("knowledge_manager", (await MeAsync(User(subject, $"idp-{groupKey}"))).Roles);
        Assert.DoesNotContain("knowledge_manager", (await MeAsync(User(subject))).Roles);
    }

    [Fact]
    public async Task Group_manager_cannot_pass_on_a_privileged_role_through_a_group()
    {
        _postgres.SkipIfUnavailable();
        var role = Unique("groupmgr");
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/roles", new { key = role, name = "Group manager", grants = new[] { new { permission = "groups.manage" } } })).StatusCode);
        var manager = User(Unique("mgr"));
        await AssignAsync(Root, new { roleKey = role, personId = await manager.PersonIdAsync(), expiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        var groupKey = Unique("ops").Replace('_', '-');
        var group = (await (await Root.PostAsync("/api/v1/groups", new { key = groupKey, name = "Ops" })).Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<Guid>();
        var friend = User(Unique("friend"));
        var member = $"/api/v1/groups/{group}/members/{await friend.PersonIdAsync()}";

        await AssignAsync(Root, new { roleKey = "agent", groupId = group });
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsync(member)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.DeleteAsync(member)).StatusCode);

        await AssignAsync(Root, new { roleKey = "system_administrator", groupId = group, expiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsync(member)).StatusCode);
        Assert.DoesNotContain("system_administrator", (await MeAsync(friend)).Roles);
        Assert.Equal(HttpStatusCode.NoContent, (await Root.PutAsync(member)).StatusCode);
        Assert.Contains("system_administrator", (await MeAsync(friend)).Roles);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.DeleteAsync(member)).StatusCode);
    }

    [Fact]
    public async Task Delegated_role_manager_cannot_escalate()
    {
        _postgres.SkipIfUnavailable();
        var managerRole = Unique("rolemgr");
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/roles", new
        {
            key = managerRole,
            name = "Role manager",
            grants = new[] { new { permission = "roles.read" }, new { permission = "roles.manage" }, new { permission = "roles.assign" } },
        })).StatusCode);
        var manager = User(Unique("mgr"));
        await AssignAsync(Root, new { roleKey = managerRole, personId = await manager.PersonIdAsync(), expiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        var target = await User(Unique("u")).PersonIdAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync("/api/v1/role-assignments", new { roleKey = "system_administrator", personId = target })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync("/api/v1/role-assignments", new { roleKey = "agent", personId = await manager.PersonIdAsync() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync("/api/v1/roles", new
        {
            key = Unique("sneaky"),
            name = "Sneaky",
            grants = new[] { new { permission = "system.manage" } },
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsync($"/api/v1/roles/{managerRole}", new
        {
            name = "Role manager",
            grants = new[] { new { permission = "roles.read", scope = "All" }, new { permission = "workitems.read", scope = "All" } },
        })).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await manager.PostAsync("/api/v1/role-assignments", new { roleKey = "agent", personId = target })).StatusCode);

        // Turning an ordinary role the manager doesn't hold into a privileged one is also blocked.
        var plain = Unique("plain");
        Assert.Equal(HttpStatusCode.Created, (await manager.PostAsync("/api/v1/roles", new { key = plain, name = "Plain", cloneFrom = "agent" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsync($"/api/v1/roles/{plain}", new
        {
            name = "Plain",
            grants = new[] { new { permission = "workitems.read", scope = "Group" }, new { permission = "roles.assign_privileged", scope = "All" } },
        })).StatusCode);
    }

    [Fact]
    public async Task Built_in_roles_cannot_be_changed_and_bootstrap_admin_cannot_assign_to_self()
    {
        _postgres.SkipIfUnavailable();

        Assert.Equal(HttpStatusCode.Conflict, (await Root.DeleteAsync("/api/v1/roles/agent")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Root.PostAsync("/api/v1/role-assignments", new { roleKey = "agent", personId = await Root.PersonIdAsync() })).StatusCode);
    }

    [Fact]
    public async Task Assignments_are_audited()
    {
        _postgres.SkipIfUnavailable();
        var person = await User(Unique("u")).PersonIdAsync();
        var id = await AssignAsync(Root, new { roleKey = "agent", personId = person, reason = "new hire" });

        var audit = await User("auditor-1", "itsm-auditors").GetJsonAsync<JsonObject>($"/api/v1/audit?entityType=access.role_assignment&entityId={id}");

        var entry = Assert.Single(audit["items"]!.AsArray())!;
        Assert.Equal("Created", entry["action"]!.GetValue<string>());
        Assert.Equal(IntegrationFactory.RootSubject, entry["actorId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Privileged_assignments_must_expire()
    {
        _postgres.SkipIfUnavailable();
        var target = await User(Unique("u")).PersonIdAsync();

        var openEnded = await Root.PostAsync("/api/v1/role-assignments", new { roleKey = "security_admin", personId = target });
        var dated = await Root.PostAsync("/api/v1/role-assignments", new { roleKey = "security_admin", personId = target, expiresAt = DateTimeOffset.UtcNow.AddYears(5) });

        Assert.Equal(HttpStatusCode.BadRequest, openEnded.StatusCode);
        Assert.Contains("expiresAt", await openEnded.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Created, dated.StatusCode);
    }

    [Fact]
    public async Task Role_edits_are_conditional_on_the_etag()
    {
        _postgres.SkipIfUnavailable();
        var key = Unique("etag");
        var created = await Root.PostAsync("/api/v1/roles", new { key, name = "Tagged", cloneFrom = "agent" });
        var createdTag = created.Headers.ETag?.Tag;
        var read = await Root.GetAsync($"/api/v1/roles/{key}");
        var update = new { name = "Renamed", grants = new[] { new { permission = "workitems.read", scope = "Group" } } };

        Assert.NotNull(createdTag);
        Assert.Equal(createdTag, read.Headers.ETag?.Tag);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Root.PutAsync($"/api/v1/roles/{key}", update)).StatusCode);

        var first = await Root.SendIfMatchAsync(HttpMethod.Put, $"/api/v1/roles/{key}", update, createdTag!);
        var second = await Root.SendIfMatchAsync(HttpMethod.Put, $"/api/v1/roles/{key}", update, createdTag!);
        var staleDelete = await Root.SendIfMatchAsync(HttpMethod.Delete, $"/api/v1/roles/{key}", null, createdTag!);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.NotEqual(createdTag, first.Headers.ETag?.Tag);
        Assert.Equal(HttpStatusCode.PreconditionFailed, second.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, staleDelete.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Root.SendIfMatchAsync(HttpMethod.Delete, $"/api/v1/roles/{key}", null, first.Headers.ETag!.Tag)).StatusCode);
    }

    [Fact]
    public async Task Built_in_roles_are_served_without_an_etag()
    {
        _postgres.SkipIfUnavailable();

        var response = await Root.GetAsync("/api/v1/roles/agent");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.ETag);
    }
}
