using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Authorization;

using Noetrum.Testing;

namespace Noetrum.Host.Tests;

/// <summary>Proves the authorization registration fails closed for undeclared or misdeclared endpoints.</summary>
public sealed class DenyByDefaultTests : IAsyncLifetime
{
    private WebApplication? _app;
    private HttpClient? _client;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication(TestAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
        builder.Services.AddNoetrumAuthorization(new ConfigurationBuilder().Build());

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapGet("/undeclared", () => "leak");
        _app.MapGet("/declared", () => "ok").RequirePermission(CorePermissions.KnowledgeRead);
        _app.MapGet("/admin", () => "ok").RequirePermission(CorePermissions.SystemManage);
        _app.MapGet("/typo", () => "ok").RequirePermission("knowledge.raed");

        await _app.StartAsync(Ct);
        _client = _app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("/undeclared", null, HttpStatusCode.Unauthorized)]
    [InlineData("/undeclared", "alice", HttpStatusCode.Forbidden)]
    [InlineData("/declared", "alice", HttpStatusCode.OK)]
    [InlineData("/admin", "alice", HttpStatusCode.Forbidden)]
    [InlineData("/typo", "alice", HttpStatusCode.Forbidden)]
    public async Task Endpoint_access(string url, string? subject, HttpStatusCode expected)
    {
        var response = await _client!.SendAsync(TestRequests.Get(url, subject), Ct);

        Assert.Equal(expected, response.StatusCode);
    }
}
