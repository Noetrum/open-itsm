using System.Diagnostics;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Noetrum.Api.Conventions;

public static class ApiConventionsExtensions
{
    public const string V1Prefix = "/api/v1";

    /// <summary>
    /// RFC 9457 Problem Details for every error response (with a trace id for support), enums
    /// serialized as strings so the public contract doesn't depend on numeric values, and numbers
    /// accepted only as JSON numbers (the web defaults also accept "3"), which keeps the contract exact.
    /// A property may be named once: which of two values was meant can't be known.
    /// </summary>
    public static IServiceCollection AddApiConventions(this IServiceCollection services)
    {
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
            options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
            options.SerializerOptions.AllowDuplicateProperties = false;
        });
        return services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            context.ProblemDetails.Instance ??= context.HttpContext.Request.Path;
            context.ProblemDetails.Extensions["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
        });
    }

    /// <summary>Route group for version 1 of the public API. Modules map their endpoints under it.</summary>
    public static RouteGroupBuilder MapApiV1(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGroup(V1Prefix);
}
