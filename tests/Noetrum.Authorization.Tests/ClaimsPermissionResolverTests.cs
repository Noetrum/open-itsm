using System.Security.Claims;
using Microsoft.Extensions.Logging;
using static Noetrum.Authorization.CorePermissions;

namespace Noetrum.Authorization.Tests;

public sealed class ClaimsPermissionResolverTests
{
    private static readonly PermissionCatalog Catalog = new([new CorePermissions()]);

    private static (ClaimsPermissionResolver Resolver, CapturingLogger<ClaimsPermissionResolver> Logger) Create(
        SecurityOptions? options = null, params IRoleAssignmentSource[] sources)
    {
        var logger = new CapturingLogger<ClaimsPermissionResolver>();
        var resolver = new ClaimsPermissionResolver(
            new StaticOptionsMonitor<SecurityOptions>(options ?? new SecurityOptions()), Catalog, new BootstrapAdminTracker(), sources, logger);
        return (resolver, logger);
    }

    private static async Task<EffectivePermissions> Resolve(ClaimsPrincipal principal, SecurityOptions? options = null) =>
        await Create(options).Resolver.ResolveAsync(principal, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Anonymous_gets_nothing()
    {
        var result = await Resolve(Principals.Anonymous());

        Assert.Empty(result.Permissions);
    }

    [Fact]
    public async Task New_person_gets_only_self_service()
    {
        var result = await Resolve(Principals.Person("alice"));

        Assert.Equal(["self_service"], result.RoleKeys);
        Assert.True(result.Has(WorkItemsRead, PermissionScope.Own));
        Assert.False(result.Has(WorkItemsRead, PermissionScope.Group));
        Assert.False(result.Has(WorkItemsUpdate));
    }

    [Fact]
    public async Task Person_without_subject_gets_nothing()
    {
        var (resolver, logger) = Create();

        var result = await resolver.ResolveAsync(Principals.Person(null, "agents"), TestContext.Current.CancellationToken);

        Assert.Empty(result.Permissions);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.EventId.Id == 1000);
    }

    [Fact]
    public async Task Mapped_group_adds_role()
    {
        var options = new SecurityOptions { GroupRoleMappings = { ["itsm-agents"] = ["agent"] } };

        var result = await Resolve(Principals.Person("bob", "itsm-agents", "unrelated"), options);

        Assert.Equal(["agent", "self_service"], result.RoleKeys);
        Assert.True(result.Has(WorkItemsUpdate, PermissionScope.Group));
        Assert.False(result.Has(WorkItemsUpdate, PermissionScope.All));
    }

    [Fact]
    public async Task Privileged_group_mapping_is_ignored_unless_explicitly_allowed()
    {
        var options = new SecurityOptions { GroupRoleMappings = { ["it-admins"] = ["system_administrator"] } };

        var denied = await Resolve(Principals.Person("carol", "it-admins"), options);
        options.AllowPrivilegedGroupMappings = true;
        var allowed = await Resolve(Principals.Person("carol", "it-admins"), options);

        Assert.False(denied.Has(SystemManage));
        Assert.True(allowed.Has(SystemManage));
    }

    [Fact]
    public async Task Bootstrap_admin_is_granted_and_logged_once()
    {
        var (resolver, logger) = Create(new SecurityOptions { BootstrapAdmins = ["root-subject"] });
        var ct = TestContext.Current.CancellationToken;

        var first = await resolver.ResolveAsync(Principals.Person("root-subject"), ct);
        await resolver.ResolveAsync(Principals.Person("root-subject"), ct);
        var other = await resolver.ResolveAsync(Principals.Person("someone-else"), ct);

        Assert.True(first.Has(RolesAssignPrivileged));
        Assert.False(other.Has(RolesAssignPrivileged));
        Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning && e.EventId.Id == 1001);
    }

    [Fact]
    public async Task Service_principal_gets_only_explicit_known_permissions_and_no_self_service()
    {
        var principal = Principals.Service(
            new Claim("roles", WorkItemsCreate),
            new Claim("scope", $"{WorkItemsRead} openid not.a_permission"));

        var result = await Resolve(principal);

        Assert.Equal([WorkItemsCreate, WorkItemsRead], result.Permissions.Order(StringComparer.Ordinal));
        Assert.Empty(result.RoleKeys);
        Assert.False(result.Has(KnowledgeRead));
    }

    [Fact]
    public async Task Configured_claim_identifies_service_principal()
    {
        var options = new SecurityOptions { ServicePrincipalClaims = [new ClaimMatch("client_type", "service")] };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "svc"), new Claim("client_type", "service")], authenticationType: "test"));

        var result = await Resolve(principal, options);

        Assert.Empty(result.Permissions);
    }

    private sealed class StaticRoleSource(params RoleDefinition[] roles) : IRoleAssignmentSource
    {
        public int Calls { get; private set; }

        public ValueTask<IReadOnlyList<RoleDefinition>> GetRolesAsync(ClaimsPrincipal principal, string subject, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult<IReadOnlyList<RoleDefinition>>(roles);
        }
    }

    private sealed class FailingRoleSource : IRoleAssignmentSource
    {
        public ValueTask<IReadOnlyList<RoleDefinition>> GetRolesAsync(ClaimsPrincipal principal, string subject, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("database unavailable");
    }

    [Fact]
    public async Task Assigned_roles_are_added_for_people()
    {
        var source = new StaticRoleSource(BuiltInRoles.Agent, BuiltInRoles.SelfService);
        var (resolver, _) = Create(null, source);

        var result = await resolver.ResolveAsync(Principals.Person("alice"), TestContext.Current.CancellationToken);

        Assert.Equal(["agent", "self_service"], result.RoleKeys.Order(StringComparer.Ordinal));
        Assert.True(result.Has(CorePermissions.WorkItemsUpdate, PermissionScope.Group));
    }

    [Fact]
    public async Task Assigned_roles_are_not_consulted_for_service_principals_or_anonymous()
    {
        var source = new StaticRoleSource(BuiltInRoles.SystemAdministrator);
        var (resolver, _) = Create(null, source);

        var service = await resolver.ResolveAsync(Principals.Service(new Claim("sub", "app-1"), new Claim("idtyp", "app")), TestContext.Current.CancellationToken);
        var anonymous = await resolver.ResolveAsync(Principals.Anonymous(), TestContext.Current.CancellationToken);

        Assert.Empty(service.Permissions);
        Assert.Empty(anonymous.Permissions);
        Assert.Equal(0, source.Calls);
    }

    [Fact]
    public async Task A_failing_source_fails_the_resolution()
    {
        var (resolver, _) = Create(null, new FailingRoleSource());

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await resolver.ResolveAsync(Principals.Person("alice"), TestContext.Current.CancellationToken));
    }
}
