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
        Assert.Equal(16, items.Count);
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
    public async Task The_sample_request_waits_for_the_sample_manager()
    {
        _postgres.SkipIfUnavailable();
        var user = new ApiClient(_http!, "2f0c7c52-8b0e-4f4e-9a53-000000000006", claims: $"iss={Issuer};name=Uma User");
        var manager = new ApiClient(_http!, "2f0c7c52-8b0e-4f4e-9a53-000000000004", claims: $"iss={Issuer};name=Morgan Manager");

        Assert.Equal(5, (await user.GetJsonAsync<JsonArray>("/api/v1/catalog")).Count);
        var pending = Assert.Single(await manager.GetJsonAsync<JsonArray>("/api/v1/approvals/mine"))!;
        Assert.Equal("Access to an application", pending["item"]!["title"]!.GetValue<string>());
        Assert.Equal("Uma User", pending["item"]!["requester"]!["displayName"]!.GetValue<string>());
        Assert.Equal("Finance reporting", pending["item"]!["catalogRequest"]!["answers"]![0]!["text"]!.GetValue<string>());
        Assert.True(pending["approval"]!["canDecide"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Loads_only_once()
    {
        _postgres.SkipIfUnavailable();
        Assert.Equal(16, (await WorkItemsAsync(DeskManager)).Count);

        using var restarted = WithSampleData(IntegrationFactory.Create(_postgres.ConnectionString!));
        using var http = restarted.CreateClient();

        Assert.Equal(16, (await WorkItemsAsync(new ApiClient(http, "qa-desk", "itsm-desk-managers"))).Count);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/ready", Ct)).StatusCode);
    }
}
