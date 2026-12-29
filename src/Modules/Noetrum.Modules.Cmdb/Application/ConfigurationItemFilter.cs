using Noetrum.Expressions.Queries;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>
/// The fields the configuration item list's JSON Logic <c>filter</c> can use. All of them are returned by the item
/// itself, to the same readers (<c>cmdb.read</c>), so a filter can't reveal anything more.
/// </summary>
public static class ConfigurationItemFilter
{
    public static readonly FieldMap<ConfigurationItem> Fields = new FieldMap<ConfigurationItem>()
        .Map("typeKey", i => i.TypeKey)
        .Map("coreTypeKey", i => i.CoreTypeKey)
        .Map("name", i => i.Name)
        .Map("description", i => i.Description)
        .Map("status", i => i.Status)
        .Map("ownerGroupId", i => i.OwnerGroupId)
        .Map("externalSource", i => i.ExternalSource)
        .Map("externalId", i => i.ExternalId)
        .Map("createdAt", i => i.CreatedAt)
        .Map("updatedAt", i => i.UpdatedAt)
        .Map("lastSeenAt", i => i.LastSeenAt)
        .Map("missingSince", i => i.MissingSince)
        .MapDocument(
            "ext",
            (i, path, variables) => JsonbFunctions.PathExists(i.Ext, path, variables),
            (i, key) => JsonbFunctions.TimeOrNull(i.Ext, key));
}
