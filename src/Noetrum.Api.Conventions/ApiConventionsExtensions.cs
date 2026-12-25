using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Noetrum.Api.Conventions;

public static class ApiConventionsExtensions
{
    public const string V1Prefix = "/api/v1";

    /// <summary>RFC 9457 Problem Details for every error response, including a trace id for support.</summary>
    public static IServiceCollection AddApiConventions(this IServiceCollection services) =>
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            context.ProblemDetails.Instance ??= context.HttpContext.Request.Path;
            context.ProblemDetails.Extensions["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
        });

    /// <summary>Route group for version 1 of the public API. Modules map their endpoints under it.</summary>
    public static RouteGroupBuilder MapApiV1(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGroup(V1Prefix);
}
