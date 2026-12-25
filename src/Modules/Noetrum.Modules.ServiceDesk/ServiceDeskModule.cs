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
            .WithSummary("Work items visible to the caller, newest first. Page with 'before'; narrow with a JSON Logic 'filter'.")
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

        return api;
    }
}
