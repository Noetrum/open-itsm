using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Application;

namespace Noetrum.Modules.ServiceDesk.OData;

/// <summary>
/// A read-only OData v4 feed of work items for Excel and Power BI. It's the work item list in another form: the same
/// permission, row-level access and filters.
/// </summary>
internal static class ODataEndpoints
{
    public const int PageSize = 500;

    public static void MapODataEndpoints(this IEndpointRouteBuilder api)
    {
        // OData describes itself ($metadata), and its $-parameters would only clutter the OpenAPI document.
        var feed = api.MapGroup("/odata").ExcludeFromDescription().AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers["OData-Version"] = "4.0";
            try
            {
                return await next(context);
            }
            catch (ODataException ex)
            {
                return Error(ex.Status, ex.Message);
            }
        });
        feed.MapGet("/", Service).WithName("ODataService").RequirePermission(CorePermissions.WorkItemsRead);
        feed.MapGet("/$metadata", () => TypedResults.Text(ODataMetadata.Xml, "application/xml")).WithName("ODataMetadata").RequirePermission(CorePermissions.WorkItemsRead);
        feed.MapGet($"/{ODataMetadata.EntitySet}", ListAsync).WithName("ODataWorkItems").RequirePermission(CorePermissions.WorkItemsRead);
        feed.MapGet($"/{ODataMetadata.EntitySet}/$count", CountAsync).WithName("ODataWorkItemsCount").RequirePermission(CorePermissions.WorkItemsRead);
    }

    private static ContentHttpResult Service(HttpRequest request) => Json(new JsonObject
    {
        ["@odata.context"] = $"{Root(request)}/$metadata",
        ["value"] = new JsonArray(new JsonObject { ["name"] = ODataMetadata.EntitySet, ["kind"] = "EntitySet", ["url"] = ODataMetadata.EntitySet }),
    });

    private static async Task<IResult> ListAsync(HttpRequest request, WorkItemService service, CancellationToken cancellationToken)
    {
        var query = ODataQuery.Parse(request.Query);
        var filter = ToListQuery(query);
        var response = new JsonObject { ["@odata.context"] = $"{Root(request)}/$metadata#{ODataMetadata.EntitySet}{(query.Selected ? $"({string.Join(',', query.Columns.Select(c => c.Name))})" : "")}" };
        if (query.Count)
        {
            response["@odata.count"] = Value(await service.CountAsync(filter, cancellationToken));
        }

        var take = Math.Min(query.Top ?? PageSize, PageSize);
        var rows = new JsonArray();
        response["value"] = rows;
        if (take > 0)
        {
            var page = Value(await service.ReadPageAsync(filter, take, query.Skip, cancellationToken));
            foreach (var item in page.Items)
            {
                var row = new JsonObject();
                foreach (var column in query.Columns)
                {
                    row[column.Name] = JsonSerializer.SerializeToNode(column.Read(item));
                }

                rows.Add(row);
            }

            var left = query.Top - page.Items.Count;
            if (page.NextCursor is { } cursor && left is null or > 0)
            {
                response["@odata.nextLink"] = NextLink(request, cursor, left);
            }
        }

        return Json(response);
    }

    private static async Task<IResult> CountAsync(HttpRequest request, WorkItemService service, CancellationToken cancellationToken) =>
        TypedResults.Text(Value(await service.CountAsync(ToListQuery(ODataQuery.Parse(request.Query)), cancellationToken)).ToString(CultureInfo.InvariantCulture), "text/plain");

    private static WorkItemQuery ToListQuery(ODataQuery query) =>
        new(TypeKey: null, CoreType: null, Status: null, Before: null, Limit: null, query.Filter, Search: null, query.Sort, query.SkipToken);

    private static T Value<T>(WorkItemResult<T> result) => result.Error is { } error
        ? throw ODataException.Invalid(string.Join(' ', error.Errors.SelectMany(e => e.Value).DefaultIfEmpty(error.Detail)))
        : result.Value!;

    /// <summary>The same request for what comes after this page.</summary>
    private static string NextLink(HttpRequest request, string cursor, int? left)
    {
        var next = new QueryBuilder(request.Query.Where(q => q.Key is not ("$skiptoken" or "$skip" or "$top" or "$count")).SelectMany(q => q.Value, (q, value) => KeyValuePair.Create(q.Key, value ?? "")))
        {
            { "$skiptoken", cursor },
        };
        if (left is { } top)
        {
            next.Add("$top", top.ToString(CultureInfo.InvariantCulture));
        }

        return $"{Root(request)}/{ODataMetadata.EntitySet}{next}";
    }

    private static string Root(HttpRequest request) => $"{request.Scheme}://{request.Host}{request.PathBase}/api/v1/odata";

    private static ContentHttpResult Json(JsonObject body, int status = StatusCodes.Status200OK) =>
        TypedResults.Text(body.ToJsonString(), "application/json;odata.metadata=minimal", statusCode: status);

    private static ContentHttpResult Error(int status, string message) =>
        Json(new JsonObject { ["error"] = new JsonObject { ["code"] = status == StatusCodes.Status501NotImplemented ? "NotImplemented" : "BadRequest", ["message"] = message } }, status);
}
