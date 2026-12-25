namespace Noetrum.Authorization.Tests;

public sealed class PermissionCatalogTests
{
    private sealed class Source(params PermissionDefinition[] permissions) : IPermissionSource
    {
        public IEnumerable<PermissionDefinition> GetPermissions() => permissions;
    }

    [Fact]
    public void Duplicate_permissions_across_modules_are_rejected()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            new PermissionCatalog([new CorePermissions(), new Source(new PermissionDefinition("workitems.read", "dup", true))]));

        Assert.Contains("more than once", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("WorkItems.Read")]
    [InlineData("workitems")]
    [InlineData("workitems.read-all")]
    public void Malformed_names_are_rejected(string name)
    {
        Assert.Throws<InvalidOperationException>(() => new PermissionCatalog([new Source(new PermissionDefinition(name, "x", false))]));
    }

    [Fact]
    public void Unscoped_permission_granted_with_narrow_scope_is_rejected()
    {
        var catalog = new PermissionCatalog([new CorePermissions()]);
        var role = new RoleDefinition("bad", "Bad", "", false, false, [new PermissionGrant(CorePermissions.MetadataManage, PermissionScope.Own)]);

        Assert.Throws<InvalidOperationException>(() => catalog.Validate(role));
    }

    [Fact]
    public void Effective_all_scope_covers_narrower_scopes()
    {
        var effective = new EffectivePermissions([new PermissionGrant(CorePermissions.WorkItemsRead, PermissionScope.All)], []);

        Assert.True(effective.Has(CorePermissions.WorkItemsRead, PermissionScope.Own));
        Assert.False(effective.Has(CorePermissions.WorkItemsUpdate));
    }

    [Fact]
    public void Role_with_privileged_permissions_must_be_marked_privileged()
    {
        var catalog = new PermissionCatalog([new CorePermissions()]);
        var role = new RoleDefinition("sneaky", "Sneaky", "", IsPrivileged: false, false, [new PermissionGrant(CorePermissions.RolesAssign)]);

        Assert.Throws<InvalidOperationException>(() => catalog.Validate(role));
    }

    [Fact]
    public void Unknown_permissions_count_as_privileged()
    {
        var catalog = new PermissionCatalog([new CorePermissions()]);

        Assert.True(catalog.IsPrivileged([new PermissionGrant("unknown.permission")]));
        Assert.False(catalog.IsPrivileged([new PermissionGrant(CorePermissions.WorkItemsRead, PermissionScope.Own)]));
    }

    [Fact]
    public void Built_in_roles_are_privileged_exactly_when_they_grant_privileged_permissions()
    {
        var catalog = new PermissionCatalog([new CorePermissions()]);

        Assert.All(BuiltInRoles.All, role => Assert.Equal(role.IsPrivileged, catalog.IsPrivileged(role.Grants)));
    }

    [Theory]
    [InlineData(CorePermissions.RolesManage)]
    [InlineData(CorePermissions.RolesAssign)]
    [InlineData(CorePermissions.RolesAssignPrivileged)]
    [InlineData(CorePermissions.GroupsManage)]
    [InlineData(CorePermissions.IntegrationsManage)]
    [InlineData(CorePermissions.SystemManage)]
    public void Access_granting_permissions_are_privileged(string permission)
    {
        var catalog = new PermissionCatalog([new CorePermissions()]);

        Assert.True(catalog.TryGet(permission, out var definition) && definition.IsPrivileged);
    }
}
