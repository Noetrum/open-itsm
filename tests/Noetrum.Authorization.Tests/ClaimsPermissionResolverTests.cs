using System.Security.Claims;
using Microsoft.Extensions.Logging;
using static Noetrum.Authorization.CorePermissions;

namespace Noetrum.Authorization.Tests;

public sealed class ClaimsPermissionResolverTests
{
    private static readonly PermissionCatalog Catalog = new([new CorePermissions()]);

    private static (ClaimsPermissionResolver Resolver, CapturingLogger<ClaimsPermissionResolver> Logger) Create(
        SecurityOptions? options = null, params IRoleAssignmentSource[] sources) => Create(options, sources, []);

    private static (ClaimsPermissionResolver Resolver, CapturingLogger<ClaimsPermissionResolver> Logger) Create(
        SecurityOptions? options, IRoleAssignmentSource[] sources, IServiceClientSource[] clients, IAccountStatusSource[]? accounts = null)
    {
        var logger = new CapturingLogger<ClaimsPermissionResolver>();
        var resolver = new ClaimsPermissionResolver(
            new StaticOptionsMonitor<SecurityOptions>(options ?? new SecurityOptions()), Catalog, new BootstrapAdminTracker(), sources, clients, accounts ?? [], logger);
        return (resolver, logger);
    }

    private static async Task<EffectivePermissions> Resolve(ClaimsPrincipal principal, SecurityOptions? options = null, params ServiceClient[] clients) =>
        await Create(options, [], [new StaticClientSource(clients)]).Resolver.ResolveAsync(principal, TestContext.Current.CancellationToken);

    private static ServiceClient Client(string clientId, params string[] permissions) => new(clientId, "Sync job", permissions, null);

    private sealed class StaticClientSource(params ServiceClient[] clients) : IServiceClientSource
    {
        public ValueTask<ServiceClient?> FindAsync(string clientId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(clients.FirstOrDefault(c => c.ClientId == clientId));
    }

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
    public async Task Deactivated_person_gets_nothing_whatever_their_token_or_the_configuration_says()
    {
        var options = new SecurityOptions { GroupRoleMappings = { ["itsm-agents"] = ["agent"] }, BootstrapAdmins = ["bob"] };
        var (resolver, logger) = Create(options, [], [], [new Deactivated("bob")]);

        var bob = await resolver.ResolveAsync(Principals.Person("bob", "itsm-agents"), TestContext.Current.CancellationToken);
        var alice = await resolver.ResolveAsync(Principals.Person("alice", "itsm-agents"), TestContext.Current.CancellationToken);

        Assert.Empty(bob.Permissions);
        Assert.Contains(logger.Entries, e => e.EventId.Id == 1006);
        Assert.Equal(["agent", "self_service"], alice.RoleKeys);
    }

    private sealed class Deactivated(string subject) : IAccountStatusSource
    {
        public ValueTask<bool> IsDeactivatedAsync(ClaimsPrincipal principal, CancellationToken cancellationToken) =>
            ValueTask.FromResult(principal.HasClaim("sub", subject));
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
    public async Task Registered_client_gets_its_grants_at_scope_all_and_no_self_service()
    {
        var principal = Principals.Service(new Claim("azp", "sync-job"));

        var result = await Resolve(principal, null, Client("sync-job", WorkItemsRead, WorkItemsCreate, "not.a_permission"));

        Assert.Equal([WorkItemsCreate, WorkItemsRead], result.Permissions.Order(StringComparer.Ordinal));
        Assert.True(result.Has(WorkItemsRead, PermissionScope.All));
        Assert.Empty(result.RoleKeys);
        Assert.False(result.Has(KnowledgeRead));
    }

    [Fact]
    public async Task Token_claims_narrow_a_client_but_never_widen_it()
    {
        var principal = Principals.Service(
            new Claim("azp", "sync-job"),
            new Claim("roles", WorkItemsCreate),
            new Claim("scope", $"{WorkItemsRead} {SystemManage} openid not.a_permission"));

        var result = await Resolve(principal, null, Client("sync-job", WorkItemsRead, WorkItemsCreate, WorkItemsUpdate));

        Assert.Equal([WorkItemsCreate, WorkItemsRead], result.Permissions.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Token_claims_that_name_no_permissions_leave_the_grant_as_is()
    {
        var principal = Principals.Service(new Claim("azp", "sync-job"), new Claim("scope", "openid api://noetrum/.default"));

        var result = await Resolve(principal, null, Client("sync-job", WorkItemsRead));

        Assert.Equal([WorkItemsRead], result.Permissions);
    }

    [Fact]
    public async Task Unregistered_client_gets_nothing_whatever_its_token_claims()
    {
        var (resolver, logger) = Create(null, [], [new StaticClientSource(Client("someone-else", WorkItemsRead))]);
        var principal = Principals.Service(new Claim("azp", "sync-job"), new Claim("roles", $"{WorkItemsRead} {SystemManage}"));

        var result = await resolver.ResolveAsync(principal, TestContext.Current.CancellationToken);

        Assert.Empty(result.Permissions);
        Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning && e.EventId.Id == 1005);
    }

    [Fact]
    public async Task Without_a_client_source_service_principals_get_nothing()
    {
        var (resolver, _) = Create();

        var result = await resolver.ResolveAsync(Principals.Service(new Claim("azp", "sync-job"), new Claim("roles", WorkItemsRead)), TestContext.Current.CancellationToken);

        Assert.Empty(result.Permissions);
    }

    [Fact]
    public async Task Service_principal_without_a_client_id_gets_nothing()
    {
        var (resolver, logger) = Create(null, [], [new StaticClientSource(Client("svc-1", WorkItemsRead))]);

        // "svc-1" is only the subject; with no azp/appid/client_id claim it can't be matched to a client.
        var result = await resolver.ResolveAsync(Principals.Service(), TestContext.Current.CancellationToken);

        Assert.Empty(result.Permissions);
        Assert.Single(logger.Entries, e => e.EventId.Id == 1004);
    }

    [Fact]
    public async Task Configured_claim_identifies_service_principal()
    {
        var options = new SecurityOptions { ServicePrincipalClaims = [new ClaimMatch("client_type", "service")] };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "svc"), new Claim("client_type", "service"), new Claim("client_id", "svc")], authenticationType: "test"));

        var result = await Resolve(principal, options, Client("svc", AuditRead));

        // Recognised as a service principal: the client's grant, not Self-Service.
        Assert.Equal([AuditRead], result.Permissions);
        Assert.Empty(result.RoleKeys);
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
