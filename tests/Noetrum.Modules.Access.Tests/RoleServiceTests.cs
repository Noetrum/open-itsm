using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Authorization;
using Noetrum.Modules.Access.Application;
using Noetrum.Modules.Access.Data;
using Noetrum.Modules.Access.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.Modules.Access.Tests;

public sealed class RoleServiceTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Can manage roles and assign non-privileged ones, but not privileged ones.</summary>
    private static readonly RoleDefinition RoleManager = new("role_manager", "Role Manager", "", IsPrivileged: true, IsBuiltIn: false,
        [new(CorePermissions.RolesRead), new(CorePermissions.RolesManage), new(CorePermissions.RolesAssign)]);

    private static readonly GrantDto[] AgentLike = [new(CorePermissions.WorkItemsRead, "Group"), new(CorePermissions.WorkItemsUpdate, "Group")];

    private readonly FakeTimeProvider _time = new(Now);
    private readonly FakeIdentity _identity = new();
    private readonly ServiceProvider _services;

    public RoleServiceTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(_time)
            .AddSingleton<ICurrentCaller>(_identity)
            .AddSingleton<ICurrentPerson>(_identity)
            .AddSingleton<IDirectory>(new FakeDirectory())
            .AddSingleton(new PermissionCatalog([new CorePermissions()]))
            .AddDbContext<AccessDbContext>(o => o.UseInMemoryDatabase(database))
            .AddScoped<RoleCatalog>()
            .AddScoped<RoleService>()
            .AddScoped<DatabaseRoleAssignmentSource>()
            .BuildServiceProvider();
        _identity.Set(Ids.Admin, roles: BuiltInRoles.SecurityAdmin);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    private async Task<T> Run<T>(Func<RoleService, Task<T>> action)
    {
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<RoleService>());
    }

    private async Task<IReadOnlyList<string>> AssignedRoleKeys(Guid person, params Guid[] groups)
    {
        var saved = (_identity.PersonId, _identity.Groups);
        _identity.PersonId = person;
        _identity.Groups = [.. groups];
        try
        {
            await using var scope = _services.CreateAsyncScope();
            var source = scope.ServiceProvider.GetRequiredService<DatabaseRoleAssignmentSource>();
            return [.. (await source.GetRolesAsync(new ClaimsPrincipal(), "x", Ct)).Select(r => r.Key).Order(StringComparer.Ordinal)];
        }
        finally
        {
            (_identity.PersonId, _identity.Groups) = saved;
        }
    }

    private async Task<string> CurrentTag(string key) =>
        EntityTag.Format((await Run(s => s.GetRoleAsync(key, Ct))).Value?.Version ?? 0);

    private async Task<AccessResult<VersionedRole>> Update(string key, UpdateRoleRequest request)
    {
        var tag = await CurrentTag(key);
        return await Run(s => s.UpdateRoleAsync(key, request, tag, Ct));
    }

    private async Task<AccessResult<bool>> Delete(string key)
    {
        var tag = await CurrentTag(key);
        return await Run(s => s.DeleteRoleAsync(key, tag, Ct));
    }

    private Task<AccessResult<RoleAssignmentDto>> Assign(string roleKey, Guid? person = null, Guid? group = null, DateTimeOffset? expires = null) =>
        Run(s => s.AssignAsync(new AssignRoleRequest(roleKey, person, group, expires, "test"), Ct));

    [Fact]
    public async Task Lists_built_in_and_custom_roles()
    {
        await Run(s => s.CreateRoleAsync(new CreateRoleRequest("desk_lite", "Desk lite", null, AgentLike, null), Ct));

        var roles = await Run(s => s.ListRolesAsync(Ct));

        Assert.Equal(BuiltInRoles.All.Count + 1, roles.Count);
        Assert.Contains(roles, r => r.Key == "desk_lite" && !r.IsBuiltIn && !r.IsPrivileged);
    }

    [Fact]
    public async Task Clone_copies_the_source_grants()
    {
        var clone = await Run(s => s.CreateRoleAsync(new CreateRoleRequest("my_agent", "My agent", null, null, "agent"), Ct));

        Assert.Equal(BuiltInRoles.Agent.Grants.Count, clone.Value!.Role.Grants.Count);
    }

    [Theory]
    [InlineData("agent", "key")]
    [InlineData("Bad Key", "key")]
    [InlineData("x", "key")]
    public async Task Create_validates_the_key(string key, string field)
    {
        var result = await Run(s => s.CreateRoleAsync(new CreateRoleRequest(key, "Name", null, AgentLike, null), Ct));

        Assert.NotNull(result.Error);
        Assert.True(result.Error.Kind == AccessErrorKind.Conflict || result.Error.Errors.ContainsKey(field));
    }

    [Theory]
    [InlineData("nope.read", null)]
    [InlineData(CorePermissions.WorkItemsRead, "Everything")]
    [InlineData(CorePermissions.WorkItemsRead, "3")]
    [InlineData(CorePermissions.MetadataManage, "Own")]
    public async Task Create_rejects_invalid_grants(string permission, string? scope)
    {
        var result = await Run(s => s.CreateRoleAsync(new CreateRoleRequest("custom", "Custom", null, [new GrantDto(permission, scope)], null), Ct));

        Assert.Equal(AccessErrorKind.Validation, result.Error?.Kind);
    }

    [Fact]
    public async Task Privileged_grants_need_assign_privileged_on_create_and_update()
    {
        _identity.Set(Ids.Admin, roles: RoleManager);

        var create = await Run(s => s.CreateRoleAsync(new CreateRoleRequest("sneaky", "Sneaky", null, [new GrantDto(CorePermissions.SystemManage, null)], null), Ct));
        await Run(s => s.CreateRoleAsync(new CreateRoleRequest("plain", "Plain", null, AgentLike, null), Ct));
        var escalate = await Update("plain", new UpdateRoleRequest("Plain", null, [.. AgentLike, new GrantDto(CorePermissions.RolesAssign, null)]));

        Assert.Equal(AccessErrorKind.Forbidden, create.Error?.Kind);
        Assert.Equal(AccessErrorKind.Forbidden, escalate.Error?.Kind);
        Assert.False((await Run(s => s.GetRoleAsync("plain", Ct))).Value!.Role.IsPrivileged);
    }

    [Fact]
    public async Task Built_in_roles_are_immutable()
    {
        var update = await Update("agent", new UpdateRoleRequest("Agent", null, AgentLike));
        var delete = await Delete("agent");

        Assert.Equal(AccessErrorKind.Conflict, update.Error?.Kind);
        Assert.Equal(AccessErrorKind.Conflict, delete.Error?.Kind);
    }

    [Fact]
    public async Task Nobody_edits_a_role_they_hold()
    {
        await Run(s => s.CreateRoleAsync(new CreateRoleRequest("desk_lite", "Desk lite", null, AgentLike, null), Ct));
        var held = new RoleDefinition("desk_lite", "Desk lite", "", false, false, []);
        _identity.Set(Ids.Admin, roles: [BuiltInRoles.SecurityAdmin, held]);

        var update = await Update("desk_lite", new UpdateRoleRequest("More", null, [new GrantDto(CorePermissions.WorkItemsRead, "All")]));
        var delete = await Delete("desk_lite");

        Assert.Equal(AccessErrorKind.Forbidden, update.Error?.Kind);
        Assert.Equal(AccessErrorKind.Forbidden, delete.Error?.Kind);
    }

    [Fact]
    public async Task Assigned_roles_cannot_be_deleted()
    {
        await Run(s => s.CreateRoleAsync(new CreateRoleRequest("desk_lite", "Desk lite", null, AgentLike, null), Ct));
        await Assign("desk_lite", person: Ids.Alice);

        Assert.Equal(AccessErrorKind.Conflict, (await Delete("desk_lite")).Error?.Kind);
    }

    [Fact]
    public async Task Assignments_feed_effective_roles_directly_and_through_groups()
    {
        Assert.Null((await Assign("agent", person: Ids.Alice)).Error);
        Assert.Null((await Assign("auditor", group: Ids.Network)).Error);

        Assert.Equal(["agent"], await AssignedRoleKeys(Ids.Alice));
        Assert.Equal(["agent", "auditor"], await AssignedRoleKeys(Ids.Alice, Ids.Network));
        Assert.Equal(["auditor"], await AssignedRoleKeys(Ids.Bob, Ids.Network));
        Assert.Empty(await AssignedRoleKeys(Ids.Bob));
    }

    [Fact]
    public async Task Expired_assignments_stop_granting_and_are_hidden_by_default()
    {
        await Assign("agent", person: Ids.Alice, expires: Now.AddHours(1));

        Assert.Equal(["agent"], await AssignedRoleKeys(Ids.Alice));
        _time.Advance(TimeSpan.FromHours(1));
        Assert.Empty(await AssignedRoleKeys(Ids.Alice));
        Assert.Empty(await Run(s => s.ListAssignmentsAsync(null, Ids.Alice, null, includeExpired: false, Ct)));
        Assert.False(Assert.Single(await Run(s => s.ListAssignmentsAsync(null, Ids.Alice, null, includeExpired: true, Ct))).IsActive);
    }

    [Fact]
    public async Task Service_records_get_no_assigned_roles()
    {
        await Assign("agent", group: Ids.Network);
        _identity.Kind = PersonKind.Service;

        Assert.Empty(await AssignedRoleKeys(Ids.Bot, Ids.Network));
    }

    [Fact]
    public async Task Privileged_roles_need_assign_privileged_to_assign_and_revoke()
    {
        var granted = await Assign("security_admin", person: Ids.Alice, expires: Later);
        _identity.Set(Ids.Admin, roles: RoleManager);

        var assign = await Assign("system_administrator", person: Ids.Bob, expires: Later);
        var revoke = await Run(s => s.RevokeAsync(granted.Value!.Id, Ct));
        var ordinary = await Assign("agent", person: Ids.Bob);

        Assert.Equal(AccessErrorKind.Forbidden, assign.Error?.Kind);
        Assert.Equal(AccessErrorKind.Forbidden, revoke.Error?.Kind);
        Assert.Null(ordinary.Error);
    }

    [Fact]
    public async Task Nobody_changes_assignments_for_themselves_or_their_groups()
    {
        _identity.Set(Ids.Admin, [Ids.Security], BuiltInRoles.SecurityAdmin);

        var self = await Assign("agent", person: Ids.Admin);
        var ownGroup = await Assign("agent", group: Ids.Security);

        Assert.Equal(AccessErrorKind.Forbidden, self.Error?.Kind);
        Assert.Equal(AccessErrorKind.Forbidden, ownGroup.Error?.Kind);
    }

    [Theory]
    [InlineData("bot")]
    [InlineData("gone")]
    [InlineData("unknown")]
    public async Task Only_active_people_receive_roles(string who)
    {
        var target = who switch { "bot" => Ids.Bot, "gone" => Ids.Gone, _ => Guid.NewGuid() };

        Assert.Equal(AccessErrorKind.Validation, (await Assign("agent", person: target)).Error?.Kind);
    }

    [Fact]
    public async Task Assignment_input_is_validated()
    {
        Assert.Equal(AccessErrorKind.Validation, (await Assign("agent")).Error?.Kind);
        Assert.Equal(AccessErrorKind.Validation, (await Assign("agent", Ids.Alice, Ids.Network)).Error?.Kind);
        Assert.Equal(AccessErrorKind.Validation, (await Assign("self_service", Ids.Alice)).Error?.Kind);
        Assert.Equal(AccessErrorKind.Validation, (await Assign("no_such_role", Ids.Alice)).Error?.Kind);
        Assert.Equal(AccessErrorKind.Validation, (await Assign("agent", Ids.Alice, expires: Now)).Error?.Kind);
        Assert.Equal(AccessErrorKind.Validation, (await Assign("agent", group: Guid.NewGuid())).Error?.Kind);
    }

    [Fact]
    public async Task Duplicate_active_assignment_conflicts()
    {
        await Assign("agent", person: Ids.Alice);

        Assert.Equal(AccessErrorKind.Conflict, (await Assign("agent", person: Ids.Alice)).Error?.Kind);
    }

    [Fact]
    public async Task Revoking_removes_the_role()
    {
        var granted = await Assign("agent", person: Ids.Alice);

        var id = granted.Value!.Id;

        Assert.True((await Run(s => s.RevokeAsync(id, Ct))).Value);
        Assert.Empty(await AssignedRoleKeys(Ids.Alice));
        Assert.Equal(AccessErrorKind.NotFound, (await Run(s => s.RevokeAsync(id, Ct))).Error?.Kind);
    }

    [Fact]
    public async Task Stored_grants_are_revalidated_on_load()
    {
        await using (var scope = _services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AccessDbContext>();
            var grants = JsonNode.Parse("""{"workitems.read":["Group","Bogus"],"removed.permission":["All"],"metadata.manage":["Own"],"roles.assign":["All"]}""")!.AsObject();
            db.Roles.Add(new CustomRole(Guid.NewGuid(), "tampered", "Tampered", "", grants, isPrivileged: false, Now));
            await db.SaveChangesAsync(Ct);
        }

        var role = (await Run(s => s.GetRoleAsync("tampered", Ct))).Value!.Role;

        Assert.Equal([new GrantDto(CorePermissions.RolesAssign, "All"), new GrantDto(CorePermissions.WorkItemsRead, "Group")], role.Grants.OrderBy(g => g.Permission, StringComparer.Ordinal));
        Assert.True(role.IsPrivileged);
    }

    private static DateTimeOffset Later => Now.AddYears(10);

    [Theory]
    [InlineData("system_administrator")]
    [InlineData("security_admin")]
    [InlineData("integration_admin")]
    [InlineData("automation_admin")]
    [InlineData("approval_admin")]
    [InlineData("settings_admin")]
    public async Task Privileged_assignments_must_expire_for_people_and_groups(string roleKey)
    {
        var toPerson = await Assign(roleKey, person: Ids.Alice);
        var toGroup = await Assign(roleKey, group: Ids.Network);
        var dated = await Assign(roleKey, person: Ids.Alice, expires: Later);

        Assert.Equal(AccessErrorKind.Validation, toPerson.Error?.Kind);
        Assert.Contains("expiresAt", toPerson.Error!.Errors.Keys);
        Assert.Equal(AccessErrorKind.Validation, toGroup.Error?.Kind);
        Assert.Null(dated.Error);
    }

    [Fact]
    public async Task Ordinary_assignments_may_be_open_ended()
    {
        Assert.Null((await Assign("agent", person: Ids.Alice)).Error);
    }

    [Fact]
    public async Task A_role_with_open_ended_assignments_cannot_become_privileged()
    {
        await Run(s => s.CreateRoleAsync(new CreateRoleRequest("helpers", "Helpers", null, AgentLike, null), Ct));
        await Assign("helpers", person: Ids.Alice);
        var escalated = AgentLike.Append(new GrantDto(CorePermissions.GroupsManage, null)).ToList();

        var blocked = await Update("helpers", new UpdateRoleRequest("Helpers", null, escalated));

        Assert.Equal(AccessErrorKind.Conflict, blocked.Error?.Kind);
    }

    [Fact]
    public async Task A_role_whose_assignments_all_expire_can_become_privileged()
    {
        await Run(s => s.CreateRoleAsync(new CreateRoleRequest("leads", "Leads", null, AgentLike, null), Ct));
        await Assign("leads", person: Ids.Alice, expires: Later);
        var escalated = AgentLike.Append(new GrantDto(CorePermissions.GroupsManage, null)).ToList();

        var updated = await Update("leads", new UpdateRoleRequest("Leads", null, escalated));

        Assert.Null(updated.Error);
        Assert.True(updated.Value!.Role.IsPrivileged);
    }

    [Fact]
    public async Task Role_edits_need_the_current_etag()
    {
        await Run(s => s.CreateRoleAsync(new CreateRoleRequest("tagged", "Tagged", null, AgentLike, null), Ct));
        var request = new UpdateRoleRequest("Renamed", null, AgentLike);

        var missing = await Run(s => s.UpdateRoleAsync("tagged", request, null, Ct));
        var wildcard = await Run(s => s.UpdateRoleAsync("tagged", request, "*", Ct));
        var stale = await Run(s => s.UpdateRoleAsync("tagged", request, "\"999999\"", Ct));
        var deleteMissing = await Run(s => s.DeleteRoleAsync("tagged", null, Ct));

        Assert.Equal(AccessErrorKind.PreconditionRequired, missing.Error?.Kind);
        Assert.Equal(AccessErrorKind.PreconditionFailed, wildcard.Error?.Kind);
        Assert.Equal(AccessErrorKind.PreconditionFailed, stale.Error?.Kind);
        Assert.Equal(AccessErrorKind.PreconditionRequired, deleteMissing.Error?.Kind);
        Assert.Null((await Update("tagged", request)).Error);
        Assert.Equal("Renamed", (await Run(s => s.GetRoleAsync("tagged", Ct))).Value!.Role.Name);
    }

    [Fact]
    public async Task Permission_errors_come_before_precondition_errors()
    {
        var update = await Run(s => s.UpdateRoleAsync("agent", new UpdateRoleRequest("Agent", null, AgentLike), null, Ct));
        var missing = await Run(s => s.UpdateRoleAsync("nope", new UpdateRoleRequest("Nope", null, AgentLike), null, Ct));

        Assert.Equal(AccessErrorKind.Conflict, update.Error?.Kind);
        Assert.Equal(AccessErrorKind.NotFound, missing.Error?.Kind);
    }

    [Fact]
    public async Task Built_in_roles_have_no_etag()
    {
        Assert.Null((await Run(s => s.GetRoleAsync("agent", Ct))).Value!.Version);
    }
}
