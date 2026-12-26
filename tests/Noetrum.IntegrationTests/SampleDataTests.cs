using System.Net;
using System.Text.Json.Nodes;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>The sample organisation loads through the real modules: its tickets pass validation and lifecycles.</summary>
public sealed class SampleDataTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Issuer = "https://idp.example.test/realms/noetrum";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public SampleDataTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = WithSampleData(IntegrationFactory.Create(postgres.ConnectionString));
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static NoetrumFactory WithSampleData(NoetrumFactory factory) => factory
        .WithSetting("SampleData:Load", "true")
        .WithSetting("SampleData:AllowInProduction", "true");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient DeskManager => new(_http!, "qa-desk", "itsm-desk-managers");

    /// <summary>The sample realm's agent, signing in with the issuer the sample people were loaded for.</summary>
    private ApiClient SampleAgent => new(_http!, "2f0c7c52-8b0e-4f4e-9a53-000000000002", "itsm-agents", $"iss={Issuer}");

    private static async Task<JsonArray> WorkItemsAsync(ApiClient client) =>
        (await client.GetJsonAsync<JsonObject>("/api/v1/work-items?limit=100"))["items"]!.AsArray();

    [Fact]
    public async Task Loads_tickets_configuration_items_and_articles_in_their_states()
    {
        _postgres.SkipIfUnavailable();

        var items = await WorkItemsAsync(DeskManager);
        Assert.Equal(15, items.Count);
        Assert.Equal(["change", "incident", "problem", "service_request"], items.Select(i => i!["coreTypeKey"]!.GetValue<string>()).Distinct().Order());
        Assert.Contains(items, i => i!["status"]!.GetValue<string>() == "closed");
        Assert.Contains(items, i => i!["status"]!.GetValue<string>() == "on_hold");

        var laptop = items.Single(i => i!["title"]!.GetValue<string>() == "Laptop for a new starter")!;
        Assert.Equal("Lucas Martin", laptop["itil"]!["requestedFor"]!["displayName"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(laptop["itil"]!["businessJustification"]?.GetValue<string>()));

        var cis = (await DeskManager.GetJsonAsync<JsonObject>("/api/v1/cmdb/items?limit=100"))["items"]!.AsArray();
        Assert.Equal(18, cis.Count);
        var server = cis.Single(c => c!["name"]!.GetValue<string>() == "srv-db-01")!;
        var serverDetail = await DeskManager.GetJsonAsync<JsonObject>($"/api/v1/cmdb/items/{server["id"]}");
        Assert.Equal("SN-SRVDB01-2025", serverDetail["ext"]!["serial_number"]!.GetValue<string>());

        var articles = (await DeskManager.GetJsonAsync<JsonObject>("/api/v1/knowledge/articles"))["items"]!.AsArray();
        Assert.Equal(4, articles.Count);
    }

    [Fact]
    public async Task The_sample_agent_signs_in_to_their_own_record_and_sees_their_queues()
    {
        _postgres.SkipIfUnavailable();

        var me = await SampleAgent.PersonIdAsync();
        var items = await WorkItemsAsync(SampleAgent);
        var titles = items.Select(i => i!["title"]!.GetValue<string>()).ToList();

        var payroll = items.Single(i => i!["title"]!.GetValue<string>() == "Payroll screens take a minute to load")!;
        Assert.Equal(me, payroll["assignee"]!["id"]!.GetValue<Guid>());
        Assert.Contains("Payroll screens take a minute to load", titles);
        Assert.Contains("Laptop screen flickering", titles);
        Assert.DoesNotContain("VPN unavailable for all remote staff", titles);
    }

    [Fact]
    public async Task Loads_only_once()
    {
        _postgres.SkipIfUnavailable();
        Assert.Equal(15, (await WorkItemsAsync(DeskManager)).Count);

        using var restarted = WithSampleData(IntegrationFactory.Create(_postgres.ConnectionString!));
        using var http = restarted.CreateClient();

        Assert.Equal(15, (await WorkItemsAsync(new ApiClient(http, "qa-desk", "itsm-desk-managers"))).Count);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/ready", Ct)).StatusCode);
    }
}
