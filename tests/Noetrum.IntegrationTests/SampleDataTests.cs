using System.Net;
using System.Text.Json.Nodes;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>The sample organisation loads through the real modules: its tickets pass validation and lifecycles.</summary>
public sealed class SampleDataTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const int TicketCount = 63;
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

    internal static NoetrumFactory WithSampleData(NoetrumFactory factory) => factory
        .WithSetting("SampleData:Load", "true")
        .WithSetting("SampleData:AllowInProduction", "true");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient DeskManager => new(_http!, "qa-desk", "itsm-desk-managers");

    /// <summary>The sample realm's agent, signing in with the issuer the sample people were loaded for.</summary>
    private ApiClient SampleAgent => new(_http!, "2f0c7c52-8b0e-4f4e-9a53-000000000002", "itsm-agents", $"iss={Issuer}");

    internal static async Task<JsonArray> WorkItemsAsync(ApiClient client) =>
        (await client.GetJsonAsync<JsonObject>("/api/v1/work-items?limit=100"))["items"]!.AsArray();

    [Fact]
    public async Task Loads_tickets_configuration_items_and_articles_in_their_states()
    {
        _postgres.SkipIfUnavailable();

        var items = await WorkItemsAsync(DeskManager);
        Assert.Equal(TicketCount, items.Count);
        Assert.Equal(["change", "incident", "problem", "service_request", "task"], items.Select(i => i!["coreTypeKey"]!.GetValue<string>()).Distinct().Order());
        Assert.Contains(items, i => i!["status"]!.GetValue<string>() == "closed");
        Assert.Contains(items, i => i!["status"]!.GetValue<string>() == "on_hold");

        var laptop = items.Single(i => i!["title"]!.GetValue<string>() == "Laptop for a new starter")!;
        Assert.Equal("Lucas Martin", laptop["itil"]!["requestedFor"]!["displayName"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(laptop["itil"]!["businessJustification"]?.GetValue<string>()));

        var cis = (await DeskManager.GetJsonAsync<JsonObject>("/api/v1/cmdb/items?limit=100"))["items"]!.AsArray();
        Assert.Equal(43, cis.Count);
        var server = cis.Single(c => c!["name"]!.GetValue<string>() == "srv-db-01")!;
        var serverDetail = await DeskManager.GetJsonAsync<JsonObject>($"/api/v1/cmdb/items/{server["id"]}");
        Assert.Equal("SN-SRVDB01-2025", serverDetail["ext"]!["serial_number"]!.GetValue<string>());

        var articles = (await DeskManager.GetJsonAsync<JsonObject>("/api/v1/knowledge/articles"))["items"]!.AsArray();
        Assert.Equal(17, articles.Count);
        Assert.Equal(["Draft", "InReview", "Published", "Retired"], articles.Select(a => a!["status"]!.GetValue<string>()).Distinct().Order());
    }

    [Fact]
    public async Task Tickets_have_a_past_that_reads_in_order()
    {
        _postgres.SkipIfUnavailable();
        var now = DateTimeOffset.UtcNow;
        var items = await WorkItemsAsync(DeskManager);

        foreach (var item in items)
        {
            var created = item!["createdAt"]!.GetValue<DateTimeOffset>();
            var updated = item["updatedAt"]!.GetValue<DateTimeOffset>();
            Assert.True(created <= updated && updated <= now, item["number"]!.GetValue<string>());
            if (item["resolvedAt"]?.GetValue<DateTimeOffset>() is { } resolved)
            {
                Assert.InRange(resolved, created, now);
            }
        }

        Assert.Contains(items, i => i!["createdAt"]!.GetValue<DateTimeOffset>() < now.AddDays(-20));
        foreach (var type in items.GroupBy(i => i!["coreTypeKey"]!.GetValue<string>()))
        {
            var dates = type.OrderBy(i => i!["number"]!.GetValue<string>(), StringComparer.Ordinal).Select(i => i!["createdAt"]!.GetValue<DateTimeOffset>()).ToList();
            Assert.True(type.Key is "service_request" or "task" || dates.SequenceEqual(dates.Order()), $"{type.Key} numbers don't follow their dates.");
        }
    }

    [Fact]
    public async Task Loads_automation_commands_views_and_service_levels()
    {
        _postgres.SkipIfUnavailable();
        var root = new ApiClient(_http!, IntegrationFactory.RootSubject);

        async Task<int> CountAsync(ApiClient who, string url) => await who.GetJsonAsync<JsonNode>(url) is var page && page is JsonArray list ? list.Count : page["items"]!.AsArray().Count;
        Assert.Equal(6, await CountAsync(root, "/api/v1/automation/rules"));
        Assert.Equal(10, await CountAsync(root, "/api/v1/commands"));
        Assert.Equal(4, await CountAsync(root, "/api/v1/sla/policies"));
        Assert.Equal(2, await CountAsync(SampleAgent, "/api/v1/me/work-item-views"));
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

        Assert.Equal(10, (await user.GetJsonAsync<JsonArray>("/api/v1/catalog")).Count);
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
        Assert.Equal(TicketCount, (await WorkItemsAsync(DeskManager)).Count);

        using var restarted = WithSampleData(IntegrationFactory.Create(_postgres.ConnectionString!));
        using var http = restarted.CreateClient();

        Assert.Equal(TicketCount, (await WorkItemsAsync(new ApiClient(http, "qa-desk", "itsm-desk-managers"))).Count);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/ready", Ct)).StatusCode);
    }
}
