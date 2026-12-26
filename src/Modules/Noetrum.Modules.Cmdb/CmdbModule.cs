using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Modules.Cmdb.Api;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Persistence;

namespace Noetrum.Modules.Cmdb;

/// <summary>Configuration management: typed configuration items, their relationships, and the work items about them.</summary>
public static class CmdbModule
{
    public static IServiceCollection AddCmdbModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CmdbDbContext>(configuration, CmdbDbContext.SchemaName, migrationOrder: 100);
        services.AddOptions<CmdbOptions>()
            .BindConfiguration(CmdbOptions.SectionName)
            .Validate(o => o.IsValid(), "Cmdb settings are invalid: MaxRelationshipsPerItem 1-10000 and MaxLinksPerWorkItem 1-1000.")
            .ValidateOnStart();
        services.TryAddScoped<CmdbService>();
        services.TryAddScoped<WorkItemLinkService>();
        return services;
    }

    public static IEndpointRouteBuilder MapCmdbEndpoints(this IEndpointRouteBuilder api)
    {
        var cmdb = api.MapGroup("/cmdb").WithTags("CMDB");

        cmdb.MapGet("/items", CmdbEndpoints.List)
            .WithName("ListConfigurationItems")
            .WithSummary("Configuration items, newest first; with q, the best matches by name and description (not paged).")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapGet("/items/{id:guid}", CmdbEndpoints.Get)
            .WithName("GetConfigurationItem")
            .WithSummary("A configuration item with its extension fields and ETag.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapPost("/items", CmdbEndpoints.Create)
            .WithName("CreateConfigurationItem")
            .WithSummary("Create a configuration item of a concrete configuration item type. The type's rules run and its fields are validated.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapPost("/items/import", CmdbEndpoints.Import)
            .WithName("ImportConfigurationItems")
            .WithSummary("Create up to 500 items at once, all or nothing: any invalid row refuses the import, with errors by row (rows[3].name). "
                + "Rows naming an existing item of the same type and name are left alone. Set dryRun to check without saving.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapPut("/items/{id:guid}", CmdbEndpoints.Update)
            .WithName("UpdateConfigurationItem")
            .WithSummary("Replace a configuration item's fields (not its type). Requires If-Match. Retire items by setting status Retired.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapGet("/items/external/{externalId}", CmdbEndpoints.GetExternal)
            .WithName("GetConfigurationItemByExternalId")
            .WithSummary("Integrations only: the item linked to this id in the calling integration's own system.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapPut("/items/external/{externalId}", CmdbEndpoints.UpsertExternal)
            .WithName("UpsertConfigurationItemByExternalId")
            .WithSummary("Integrations only: create (201) or replace (200) the item linked to this id in the calling integration's system. "
                + "If-Match is optional; the type can't change (409). Each sync records lastSeenAt (at most hourly when nothing changed), which changes the ETag.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapPost("/items/external", CmdbEndpoints.UpsertBatch)
            .WithName("UpsertConfigurationItemsByExternalId")
            .WithSummary("Integrations only: upsert up to 100 items by external id, each as the single PUT without If-Match would. "
                + "Entries are independent; each result is created, updated or failed (with errors).")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapGet("/items/{id:guid}/relationships", CmdbEndpoints.ListRelationships)
            .WithName("ListConfigurationItemRelationships")
            .WithSummary("The item's relationships in both directions, with the item at the other end.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapPost("/items/{id:guid}/relationships", CmdbEndpoints.AddRelationship)
            .WithName("AddConfigurationItemRelationship")
            .WithSummary("Relate the item (the source) to a target: \"source kind target\", e.g. an application RunsOn a server.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapDelete("/relationships/{relationshipId:guid}", CmdbEndpoints.RemoveRelationship)
            .WithName("RemoveConfigurationItemRelationship")
            .WithSummary("Remove a relationship.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapGet("/items/{id:guid}/work-items", CmdbEndpoints.ListWorkItems)
            .WithName("ListConfigurationItemWorkItems")
            .WithSummary("Work items linked to the item, among those the caller may read.")
            .RequirePermission(CorePermissions.CmdbRead);

        // ServiceDesk decides about the work item itself: reading needs read access, linking needs workitems.update.
        var workItem = api.MapGroup("/work-items/{id:guid}/configuration-items").WithTags("CMDB").RequirePermission(CorePermissions.CmdbRead);

        workItem.MapGet("/", CmdbEndpoints.ListForWorkItem)
            .WithName("ListWorkItemConfigurationItems")
            .WithSummary("Configuration items the work item is about.");

        workItem.MapPut("/{itemId:guid}", CmdbEndpoints.Link)
            .WithName("LinkWorkItemConfigurationItem")
            .WithSummary("Link a configuration item to the work item. Needs workitems.update on the work item. Linking twice is fine.");

        workItem.MapDelete("/{itemId:guid}", CmdbEndpoints.Unlink)
            .WithName("UnlinkWorkItemConfigurationItem")
            .WithSummary("Remove a configuration item from the work item. Needs workitems.update on the work item.");

        return api;
    }
}
