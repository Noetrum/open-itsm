using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Authorization;

using Noetrum.Testing;

namespace Noetrum.Host.Tests;

/// <summary>
/// Architecture guard: every endpoint must state its authorization intent explicitly. The fallback
/// policy already denies undeclared endpoints at runtime; this catches them at build time instead.
/// </summary>
public sealed class EndpointAuthorizationCoverageTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_endpoint_declares_permission_authenticated_or_anonymous(bool docsEnabled)
    {
        using var factory = new NoetrumFactory().WithSetting("ApiDocs:Enabled", docsEnabled ? "true" : "false");
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        var catalog = factory.Services.GetRequiredService<PermissionCatalog>();

        Assert.NotEmpty(endpoints);
        foreach (var endpoint in endpoints)
        {
            var metadata = endpoint.Metadata;
            var permission = metadata.GetMetadata<RequiredPermissionMetadata>();
            var declared = permission is not null
                || metadata.GetMetadata<AnyAuthenticatedUserMetadata>() is not null
                || metadata.GetMetadata<IAllowAnonymous>() is not null;

            Assert.True(declared, $"Endpoint '{endpoint.DisplayName}' has no RequirePermission, AllowAnyAuthenticatedUser or AllowAnonymous.");

            if (permission is not null)
            {
                Assert.True(catalog.TryGet(permission.Permission, out _), $"Endpoint '{endpoint.DisplayName}' requires unknown permission '{permission.Permission}'.");
            }
        }
    }

    [Fact]
    public void Anonymous_endpoints_are_limited_to_an_explicit_allowlist()
    {
        using var factory = new NoetrumFactory().WithSetting("ApiDocs:Enabled", "true");

        Assert.Equal(["/app-config.json", "/health", "/health/live", "/health/ready"], AnonymousRoutes(factory));
    }

    [Fact]
    public void Serving_the_web_app_adds_only_its_fallbacks()
    {
        var webRoot = Directory.CreateTempSubdirectory("noetrum-web-");
        try
        {
            File.WriteAllText(Path.Combine(webRoot.FullName, "index.html"), "<!doctype html>");
            using var factory = new NoetrumFactory().WithSetting("WebApp:RootPath", webRoot.FullName);

            Assert.Equal(
                ["/api/{**path}", "/app-config.json", "/health", "/health/live", "/health/ready", "{*path:nonfile}"],
                AnonymousRoutes(factory));
        }
        finally
        {
            webRoot.Delete(recursive: true);
        }
    }

    private static List<string> AnonymousRoutes(NoetrumFactory factory) =>
        [.. factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(e => e.RoutePattern.RawText ?? string.Empty)
            .Where(route => !route.StartsWith("/scalar", StringComparison.Ordinal) && !route.StartsWith("/openapi", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];
}
