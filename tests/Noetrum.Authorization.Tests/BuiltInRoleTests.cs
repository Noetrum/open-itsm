using static Noetrum.Authorization.CorePermissions;

namespace Noetrum.Authorization.Tests;

/// <summary>Least-privilege invariants for the built-in roles. A failure here means a role gained power it shouldn't have.</summary>
public sealed class BuiltInRoleTests
{
    private static readonly PermissionCatalog Catalog = new([new CorePermissions()]);

    /// <summary>Permissions that let a holder grant access, mint credentials or change the system itself.</summary>
    private static readonly string[] EscalationPermissions =
        [RolesManage, RolesAssign, RolesAssignPrivileged, IntegrationsManage, SystemManage];

    public static TheoryData<string> RoleKeys => [.. BuiltInRoles.All.Select(r => r.Key)];

    [Theory]
    [MemberData(nameof(RoleKeys))]
    public void Role_only_grants_known_permissions_with_valid_scopes(string key)
    {
        BuiltInRoles.TryGet(key, out var role);

        Catalog.Validate(role);
    }

    [Fact]
    public void Role_keys_are_unique()
    {
        Assert.Equal(BuiltInRoles.All.Count, BuiltInRoles.All.Select(r => r.Key).Distinct().Count());
    }

    [Fact]
    public void Self_service_is_limited_to_own_records()
    {
        var role = BuiltInRoles.SelfService;

        Assert.False(role.IsPrivileged);
        Assert.All(
            role.Grants.Where(g => Catalog.TryGet(g.Permission, out var p) && p.IsScoped),
            g => Assert.Equal(PermissionScope.Own, g.Scope));
        Assert.Equal(
            [KnowledgeRead, WorkItemsAttach, WorkItemsComment, WorkItemsCreate, WorkItemsRead],
            role.Grants.Select(g => g.Permission).Distinct().Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(RoleKeys))]
    public void Escalation_permissions_are_only_granted_by_privileged_roles(string key)
    {
        BuiltInRoles.TryGet(key, out var role);

        if (!role.IsPrivileged)
        {
            Assert.DoesNotContain(role.Grants, g => EscalationPermissions.Contains(g.Permission));
        }
    }

    [Fact]
    public void Only_system_administrator_holds_every_permission()
    {
        var everything = Catalog.All.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

        var holders = BuiltInRoles.All
            .Where(r => everything.IsSubsetOf(r.Grants.Select(g => g.Permission)))
            .Select(r => r.Key);

        Assert.Equal([BuiltInRoles.SystemAdministrator.Key], holders);
        Assert.True(BuiltInRoles.SystemAdministrator.IsPrivileged);
    }

    [Theory]
    [InlineData("configuration_admin")]
    [InlineData("security_admin")]
    [InlineData("integration_admin")]
    [InlineData("automation_admin")]
    [InlineData("approval_admin")]
    [InlineData("settings_admin")]
    [InlineData("knowledge_manager")]
    [InlineData("cmdb_manager")]
    public void Administrative_roles_have_no_ticket_data_access(string key)
    {
        BuiltInRoles.TryGet(key, out var role);

        Assert.DoesNotContain(role.Grants, g => g.Permission.StartsWith("workitems.", StringComparison.Ordinal));
        Assert.DoesNotContain(role.Grants, g => g.Permission == ReportsRead);
    }

    [Fact]
    public void Self_service_users_cannot_see_the_cmdb_and_only_cmdb_managers_change_it()
    {
        Assert.DoesNotContain(BuiltInRoles.SelfService.Grants, g => g.Permission.StartsWith("cmdb.", StringComparison.Ordinal));
        Assert.Equal(
            [BuiltInRoles.CmdbManager.Key, BuiltInRoles.SystemAdministrator.Key],
            BuiltInRoles.All.Where(r => r.Grants.Any(g => g.Permission == CmdbManage)).Select(r => r.Key));
    }

    [Fact]
    public void Cmdb_managers_can_look_up_people_to_name_owners()
    {
        Assert.Contains(BuiltInRoles.CmdbManager.Grants, g => g.Permission == PeopleRead);
        Assert.DoesNotContain(BuiltInRoles.CmdbManager.Grants, g => g.Permission == PeopleManage);
    }

    [Fact]
    public void Configuration_admin_cannot_manage_security()
    {
        Assert.DoesNotContain(BuiltInRoles.ConfigurationAdmin.Grants, g => g.Permission.StartsWith("roles.", StringComparison.Ordinal));
    }

    [Fact]
    public void Automation_is_privileged_and_separate_from_configuration()
    {
        Assert.True(Catalog.All.Single(p => p.Name == AutomationManage).IsPrivileged);
        Assert.DoesNotContain(BuiltInRoles.ConfigurationAdmin.Grants, g => g.Permission == AutomationManage);
        Assert.True(BuiltInRoles.AutomationAdmin.IsPrivileged);
        Assert.Equal([AutomationManage, PeopleRead], BuiltInRoles.AutomationAdmin.Grants.Select(g => g.Permission));
    }

    [Fact]
    public void Auditor_is_read_only()
    {
        Assert.All(
            BuiltInRoles.Auditor.Grants,
            g => Assert.True(
                g.Permission.EndsWith(".read", StringComparison.Ordinal) || g.Permission is WorkItemsReadInternal or CmdbReadHistory,
                $"Auditor grants non-read permission {g.Permission}"));
    }

    [Fact]
    public void Only_staff_see_internal_notes()
    {
        Assert.DoesNotContain(BuiltInRoles.SelfService.Grants, g => g.Permission == WorkItemsReadInternal);
        Assert.Equal([PermissionScope.Assigned, PermissionScope.Group],
            BuiltInRoles.Agent.Grants.Where(g => g.Permission == WorkItemsReadInternal).Select(g => g.Scope));
    }

    [Fact]
    public void Agents_are_scoped_to_their_work_not_all_records()
    {
        foreach (var role in new[] { BuiltInRoles.Agent, BuiltInRoles.TeamLead })
        {
            Assert.DoesNotContain(role.Grants, g => g.Scope == PermissionScope.All && Catalog.TryGet(g.Permission, out var p) && p.IsScoped);
        }
    }
}
