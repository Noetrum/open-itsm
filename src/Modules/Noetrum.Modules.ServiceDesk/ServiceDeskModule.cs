using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Api;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Persistence;

namespace Noetrum.Modules.ServiceDesk;

/// <summary>The work item family: incidents, requests, problems, changes, tasks and admin-derived types.</summary>
public static class ServiceDeskModule
{
    public const string MergePatchContentType = "application/merge-patch+json";

    public static IServiceCollection AddServiceDeskModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<ServiceDeskDbContext>(configuration, ServiceDeskDbContext.SchemaName, migrationOrder: 20);
        services.TryAddScoped<WorkItemService>();
        services.TryAddScoped<IWorkItemAutomation, WorkItemAutomation>();
        services.TryAddScoped<IWorkItemIntake, WorkItemIntake>();
        services.TryAddScoped<IWorkItemReader>(sp => sp.GetRequiredService<IWorkItemAutomation>());
        services.TryAddScoped<IWorkItemVisibility, WorkItemVisibility>();
        services.TryAddScoped<TypeApiDocument>();
        return services;
    }

    public static IEndpointRouteBuilder MapServiceDeskEndpoints(this IEndpointRouteBuilder api)
    {
        var items = api.MapGroup("/work-items").WithTags("Work items");

        // Endpoint policies require the permission at any scope; WorkItemService applies the scope per record.
        items.MapPost("/", WorkItemEndpoints.Create)
            .WithName("CreateWorkItem")
            .WithSummary("Create a work item of any concrete work item type, including admin-derived types.")
            .RequirePermission(CorePermissions.WorkItemsCreate);

        items.MapGet("/", WorkItemEndpoints.List)
            .WithName("ListWorkItems")
            .WithSummary("Work items visible to the caller, newest first. Page with 'before'; narrow with a JSON Logic 'filter' or a text search 'q'.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapGet("/{id:guid}", WorkItemEndpoints.Get)
            .WithName("GetWorkItem")
            .WithSummary("A work item. The ETag header is the version to send as If-Match when updating.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapPatch("/{id:guid}", WorkItemEndpoints.Update)
            .WithName("UpdateWorkItem")
            .WithSummary("Update a work item with JSON Merge Patch. Requires If-Match.")
            .Accepts<JsonObject>(MergePatchContentType)
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        items.MapPost("/{id:guid}/notes", WorkItemEndpoints.AddNote)
            .WithName("AddWorkItemNote")
            .WithSummary("Add a Public or Internal note. Notes are append-only. Internal notes need workitems.read_internal on the item.")
            .RequirePermission(CorePermissions.WorkItemsComment);

        items.MapGet("/{id:guid}/notes", WorkItemEndpoints.ListNotes)
            .WithName("ListWorkItemNotes")
            .WithSummary("Notes on a work item, newest first. Internal notes are included only with workitems.read_internal.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapGet("/{id:guid}/timeline", WorkItemEndpoints.Timeline)
            .WithName("GetWorkItemTimeline")
            .WithSummary("Creation, changes and notes, newest first. Without workitems.read_internal only status changes and public notes are shown.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapGet("/{id:guid}/external-refs", TypeItemEndpoints.ListExternalRefs)
            .WithName("ListWorkItemExternalRefs")
            .WithSummary("Ids of this work item in other systems, by the integration that linked them.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapGet("/{id:guid}/relations", WorkItemEndpoints.ListRelations)
            .WithName("ListWorkItemRelations")
            .WithSummary("Work items related to this one (caused by, fixed by, duplicate of, related to), among those the caller can read.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapPost("/{id:guid}/relations", WorkItemEndpoints.AddRelation)
            .WithName("AddWorkItemRelation")
            .WithSummary("Relate this work item to another. Needs workitems.update on this item and read access to the other. Adding an existing relation returns it.")
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        items.MapDelete("/{id:guid}/relations/{relationId:guid}", WorkItemEndpoints.RemoveRelation)
            .WithName("RemoveWorkItemRelation")
            .WithSummary("Remove a relation from either of its items. Needs workitems.update on the item in the path.")
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        // The same operations scoped to one type, so generated clients get a typed model per type (see the live document).
        var typed = api.MapGroup("/types/{typeKey}/items").WithTags("Work items by type");

        typed.MapGet("/", TypeItemEndpoints.List)
            .WithName("ListWorkItemsOfType")
            .WithSummary("Work items of exactly this type (not derived types) visible to the caller, newest first.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        typed.MapPost("/", TypeItemEndpoints.Create)
            .WithName("CreateWorkItemOfType")
            .WithSummary("Create a work item of this type. Leave typeKey out of the body.")
            .RequirePermission(CorePermissions.WorkItemsCreate);

        typed.MapGet("/{id:guid}", TypeItemEndpoints.Get)
            .WithName("GetWorkItemOfType")
            .WithSummary("A work item of this type, with its ETag. Items of other types are not found here.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        typed.MapPatch("/{id:guid}", TypeItemEndpoints.Update)
            .WithName("UpdateWorkItemOfType")
            .WithSummary("Update a work item of this type with JSON Merge Patch. Requires If-Match.")
            .Accepts<JsonObject>(MergePatchContentType)
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        typed.MapGet("/external/{externalId}", TypeItemEndpoints.GetByExternalId)
            .WithName("GetWorkItemByExternalId")
            .WithSummary("The work item the calling integration linked to this external id.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        typed.MapPut("/external/{externalId}", TypeItemEndpoints.Upsert)
            .WithName("UpsertWorkItemByExternalId")
            .WithSummary("Integrations only: create the work item linked to this external id (201) or merge-patch it (200). Ids are per integration. If-None-Match: * only creates; If-Match only updates that version.")
            .RequirePermission(CorePermissions.WorkItemsCreate);

        api.MapGet("/openapi/types.json", TypeItemEndpoints.LiveDocument)
            .WithTags("Work items by type")
            .WithName("GetLiveTypeApiDocument")
            .WithSummary("Live OpenAPI 3.1 document for /types/{key}/items with this installation's types, fields, choices and statuses. Signed-in users only.")
            .Produces<JsonObject>()
            .AllowAnyAuthenticatedUser();

        return api;
    }
}
