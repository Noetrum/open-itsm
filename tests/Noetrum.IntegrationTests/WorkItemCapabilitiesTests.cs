using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

public sealed class WorkItemCapabilitiesTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public WorkItemCapabilitiesTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString);
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Capabilities_follow_each_permissions_scope_on_the_item()
    {
        _postgres.SkipIfUnavailable();
        var requester = new ApiClient(_http!, $"cap-req-{Guid.NewGuid():N}"[..20]);
        var created = await requester.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "Laptop won't boot" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!.Id;
        var url = $"/api/v1/work-items/{id}/capabilities";

        Assert.Equal(new WorkItemCapabilities(CanUpdate: false, CanAssign: false, CanComment: true, CanWriteInternal: false), await requester.GetJsonAsync<WorkItemCapabilities>(url));
        Assert.Equal(new WorkItemCapabilities(true, true, true, true), await new ApiClient(_http!, "cap-desk", "itsm-desk-managers").GetJsonAsync<WorkItemCapabilities>(url));

        // Someone who can't read the item learns nothing about it.
        Assert.Equal(HttpStatusCode.NotFound, (await new ApiClient(_http!, "cap-other").GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await new ApiClient(_http!, "cap-agent", "itsm-agents").GetAsync(url)).StatusCode);
    }
}
