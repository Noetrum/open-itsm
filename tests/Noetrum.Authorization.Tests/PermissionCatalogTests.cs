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
}
