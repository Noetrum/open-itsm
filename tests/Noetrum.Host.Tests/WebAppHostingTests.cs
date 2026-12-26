using System.Net;
using System.Net.Http.Json;
using Noetrum.Testing;

namespace Noetrum.Host.Tests;

/// <summary>The API serves the built web app from its own origin without ever shadowing API routes.</summary>
public sealed class WebAppHostingTests : IDisposable
{
    private const string Shell = "<!doctype html><title>Noetrum</title><div id=\"root\"></div>";

    private readonly DirectoryInfo _webRoot = Directory.CreateTempSubdirectory("noetrum-web-");
    private readonly NoetrumFactory _factory;
    private readonly HttpClient _client;

    public WebAppHostingTests()
    {
        File.WriteAllText(Path.Combine(_webRoot.FullName, "index.html"), Shell);
        Directory.CreateDirectory(Path.Combine(_webRoot.FullName, "assets"));
        File.WriteAllText(Path.Combine(_webRoot.FullName, "assets", "index-abc123.js"), "console.log('app');");

        _factory = new NoetrumFactory().WithSetting("WebApp:RootPath", _webRoot.FullName);
        _client = _factory.CreateClient();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        _webRoot.Delete(recursive: true);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/work-items")]
    [InlineData("/work-items/new")]
    [InlineData("/auth/callback")]
    public async Task Client_side_routes_load_the_app_shell_anonymously(string path)
    {
        var response = await _client.GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Shell, await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task App_shell_gets_a_strict_policy_that_only_allows_this_origin_and_the_identity_provider()
    {
        var response = await _client.GetAsync("/", Ct);

        var csp = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("default-src 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("script-src 'self';", csp, StringComparison.Ordinal);
        Assert.Contains("connect-src 'self' https://idp.example.test;", csp, StringComparison.Ordinal);
        Assert.Contains("frame-src https://idp.example.test;", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("object-src 'none'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe", csp, StringComparison.Ordinal);
        // Silent sign-in renewal loads the app in a same-origin iframe.
        Assert.Equal("SAMEORIGIN", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task Fingerprinted_assets_are_cached_for_a_year()
    {
        var response = await _client.GetAsync("/assets/index-abc123.js", Ct);

        var cacheControl = response.Headers.CacheControl;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(cacheControl?.Public);
        Assert.Equal(TimeSpan.FromDays(365), cacheControl?.MaxAge);
        Assert.Contains(cacheControl?.Extensions ?? [], e => e.Name == "immutable");
    }

    [Fact]
    public async Task Missing_files_are_not_answered_with_the_app_shell()
    {
        var response = await _client.GetAsync("/assets/missing.js", Ct);

        // Paths that match nothing fall under the deny-by-default policy, so anonymous callers get 401.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/no-such-thing")]
    [InlineData("/api")]
    public async Task Unknown_api_paths_stay_404_problems(string path)
    {
        var response = await _client.SendAsync(TestRequests.Get(path, "alice"), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Api_routes_still_require_authentication_and_keep_their_headers()
    {
        var anonymous = await _client.GetAsync("/api/v1/me", Ct);
        var signedIn = await _client.SendAsync(TestRequests.Get("/api/v1/me", "alice"), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        Assert.Equal("DENY", signedIn.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("default-src 'none'; frame-ancestors 'none'", signedIn.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task App_config_defaults_to_the_api_identity_provider()
    {
        var response = await _client.GetAsync(WebAppHosting.ConfigPath, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        var config = await response.Content.ReadFromJsonAsync<WebAppConfig>(Ct);
        Assert.Equal(new WebAppConfig("https://idp.example.test/realms/noetrum", "noetrum-web", "https://github.com/Noetrum/open-itsm/blob/main/docs/admin/"), config);
    }

    [Fact]
    public async Task App_config_uses_the_browser_facing_authority_when_set()
    {
        using var factory = new NoetrumFactory()
            .WithSetting("WebApp:RootPath", _webRoot.FullName)
            .WithSetting("WebApp:OidcAuthority", "https://login.example.com/realms/noetrum")
            .WithSetting("WebApp:OidcClientId", "itsm-spa")
            .WithSetting("WebApp:DocsBaseUrl", "https://docs.example.com/noetrum");
        using var client = factory.CreateClient();

        var config = await client.GetFromJsonAsync<WebAppConfig>(WebAppHosting.ConfigPath, Ct);
        var csp = (await client.GetAsync("/", Ct)).Headers.GetValues("Content-Security-Policy").Single();

        Assert.Equal(new WebAppConfig("https://login.example.com/realms/noetrum", "itsm-spa", "https://docs.example.com/noetrum/"), config);
        Assert.Contains("connect-src 'self' https://login.example.com;", csp, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_build_only_the_config_is_served()
    {
        using var factory = new NoetrumFactory().WithSetting("WebApp:RootPath", Path.Combine(_webRoot.FullName, "missing"));
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/work-items", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(WebAppHosting.ConfigPath, Ct)).StatusCode);
    }

    [Fact]
    public async Task Disabled_serves_neither_app_nor_config()
    {
        using var factory = new NoetrumFactory()
            .WithSetting("WebApp:RootPath", _webRoot.FullName)
            .WithSetting("WebApp:Enabled", "false");
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(WebAppHosting.ConfigPath, Ct)).StatusCode);
    }
}
