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

    internal static NoetrumFactory WithSampleData(NoetrumFactory factory) => factory
        .WithSetting("SampleData:Load", "true")
        .WithSetting("SampleData:AllowInProduction", "true");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient DeskManager => new(_http!, "qa-desk", "itsm-desk-managers");

    /// <summary>The sample realm's agent, signing in with the issuer the sample people were loaded for.</summary>
    private ApiClient SampleAgent => new(_http!, "2f0c7c52-8b0e-4f4e-9a53-000000000002", "itsm-agents", $"iss={Issuer}");

    internal static Task<List<JsonNode>> WorkItemsAsync(ApiClient client) => AllPagesAsync(client, "/api/v1/work-items");

    private static async Task<List<JsonNode>> AllPagesAsync(ApiClient client, string url)
    {
        var items = new List<JsonNode>();
        for (string? before = null; ;)
        {
            var page = await client.GetJsonAsync<JsonObject>($"{url}?limit=100{(before is null ? "" : $"&before={before}")}");
            items.AddRange(page["items"]!.AsArray().Select(i => i!));
            before = page["nextBefore"]?.GetValue<string>();
            if (before is null)
            {
                return items;
            }
        }
    }

    private static string Text(JsonNode item, string field) => item[field]!.GetValue<string>();

    private static DateTimeOffset At(JsonNode item, string field) => item[field]!.GetValue<DateTimeOffset>();

    private static Guid? PersonId(JsonNode? person) => person?["id"]?.GetValue<Guid>();

    private async Task<List<JsonNode>> ApprovalsAsync(JsonNode item) =>
        [.. (await DeskManager.GetJsonAsync<JsonArray>($"/api/v1/work-items/{Text(item, "id")}/approvals")).Select(a => a!)];

    [Fact]
    public async Task Loads_tickets_configuration_items_and_articles_in_their_states()
    {
        _postgres.SkipIfUnavailable();

        var items = await WorkItemsAsync(DeskManager);
        int Count(string type) => items.Count(i => Text(i, "coreTypeKey") == type);
        Assert.InRange(Count("incident"), 100, 200);
        Assert.InRange(Count("service_request"), 80, 200);
        Assert.InRange(Count("change"), 60, 120);
        Assert.InRange(Count("problem"), 10, 30);
        Assert.Equal(["change", "incident", "problem", "service_request", "task"], items.Select(i => i!["coreTypeKey"]!.GetValue<string>()).Distinct().Order());
        Assert.Contains(items, i => i!["status"]!.GetValue<string>() == "closed");
        Assert.Contains(items, i => i!["status"]!.GetValue<string>() == "on_hold");

        var laptop = items.Single(i => i!["title"]!.GetValue<string>() == "Laptop for a new starter")!;
        Assert.Equal("Lucas Martin", laptop["itil"]!["requestedFor"]!["displayName"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(laptop["itil"]!["businessJustification"]?.GetValue<string>()));

        var cis = await AllPagesAsync(DeskManager, "/api/v1/cmdb/items");
        Assert.InRange(cis.Count, 140, 250);
        var server = cis.Single(c => c!["name"]!.GetValue<string>() == "srv-db-01")!;
        var serverDetail = await DeskManager.GetJsonAsync<JsonObject>($"/api/v1/cmdb/items/{server["id"]}");
        Assert.Equal("srv-db-01.noetrum.test", serverDetail["ext"]!["host_name"]!.GetValue<string>());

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
            Assert.True(dates.SequenceEqual(dates.Order()), $"{type.Key} numbers don't follow their dates.");
        }
    }

    [Fact]
    public async Task Changes_have_the_approval_they_need_before_work_starts()
    {
        _postgres.SkipIfUnavailable();
        var now = DateTimeOffset.UtcNow;
        var changes = (await WorkItemsAsync(DeskManager)).Where(i => Text(i, "coreTypeKey") == "change").ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var change in changes)
        {
            var what = $"{Text(change, "number")} {Text(change, "title")}";
            var itil = change["itil"]!;
            var (start, end) = (At(itil, "plannedStartAt"), At(itil, "plannedEndAt"));
            Assert.True(At(change, "createdAt") < start && start < end, what);
            Assert.All(["implementationPlan", "backoutPlan", "testPlan"], plan => Assert.False(string.IsNullOrWhiteSpace(itil[plan]?.GetValue<string>()), what));
            var code = itil["resolutionCode"]?.GetValue<string>();
            var worked = Text(change, "status") is "in_progress" or "resolved" || (Text(change, "status") == "closed" && code != "cancelled");
            Assert.True(worked ? start <= now : code == "cancelled" || end > now, $"{what}: its window and status don't agree.");
            if (change["resolvedAt"]?.GetValue<DateTimeOffset>() is { } resolved && code != "cancelled")
            {
                Assert.InRange(resolved, start, end);
            }

            var approvals = await ApprovalsAsync(change);
            seen.UnionWith(approvals.Select(a => Text(a, "status")));
            if (Text(itil, "changeType") == "standard")
            {
                Assert.True(approvals.Count == 0, $"{what}: standard changes are pre-authorised.");
                continue;
            }

            Assert.True(approvals.Count > 0, $"{what}: nobody was asked to approve it.");
            Assert.All(approvals, a => Assert.Equal(Text(itil, "changeType") == "normal" ? "normal_change" : "emergency_change", Text(a, "policyKey")));
            AssertDecidedFairly(change, approvals, what);
            if (worked)
            {
                var approved = Assert.Single(approvals, a => Text(a, "status") == "Approved");
                Assert.True(At(approved, "completedAt") <= start, $"{what}: approved after its window opened.");
            }
        }

        Assert.Equal(["Approved", "Cancelled", "Pending", "Rejected", "Superseded"], seen.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Catalog_requests_are_approved_before_anyone_works_on_them()
    {
        _postgres.SkipIfUnavailable();
        var requests = (await WorkItemsAsync(DeskManager)).Where(i => Text(i, "coreTypeKey") == "service_request").ToList();
        var checkedAny = false;
        foreach (var request in requests)
        {
            var approvals = await ApprovalsAsync(request);
            if (approvals.Count == 0)
            {
                continue;
            }

            checkedAny = true;
            var what = $"{Text(request, "number")} {Text(request, "title")}";
            AssertDecidedFairly(request, approvals, what);
            var status = Assert.Single(approvals.Select(a => Text(a, "status")));
            Assert.True(
                Text(request, "status") switch
                {
                    "new" => status is "Pending" or "Approved",
                    "closed" when request["itil"]!["resolutionCode"]!.GetValue<string>() == "rejected" => status == "Rejected",
                    _ => status == "Approved",
                },
                $"{what} is {Text(request, "status")} with an approval that is {status}.");
        }

        Assert.True(checkedAny);
    }

    /// <summary>Every decided stage was decided once, by one of its approvers, who isn't involved and gave no other stage.</summary>
    private static void AssertDecidedFairly(JsonNode item, List<JsonNode> approvals, string what)
    {
        Guid?[] involved = [PersonId(item["requester"]), PersonId(item["assignee"]), PersonId(item["itil"]!["requestedFor"])];
        foreach (var approval in approvals)
        {
            var stages = approval["stages"]!.AsArray().Select(s => s!).ToList();
            var deciders = new List<Guid?>();
            foreach (var stage in stages)
            {
                var decisions = stage["decisions"]!.AsArray();
                Assert.True(decisions.Count == (Text(stage, "status") is "Approved" or "Rejected" ? 1 : 0), what);
                foreach (var decision in decisions)
                {
                    var by = PersonId(decision!["person"]);
                    Assert.Contains(stage["approvers"]!.AsArray(), a => PersonId(a) == by);
                    Assert.True(Text(decision, "verdict") == "Approved" || !string.IsNullOrWhiteSpace(decision["comment"]?.GetValue<string>()), $"{what}: rejected without a reason.");
                    deciders.Add(by);
                }
            }

            Assert.Equal(deciders.Count, deciders.Distinct().Count());

            // Catalog requests get their assignee after approval; changes have theirs from the start.
            Assert.DoesNotContain(deciders, d => involved.Contains(d));
        }
    }

    [Fact]
    public async Task Tickets_are_filled_in_as_far_as_their_status_says()
    {
        _postgres.SkipIfUnavailable();
        foreach (var item in await WorkItemsAsync(DeskManager))
        {
            var what = $"{Text(item, "number")} {Text(item, "title")}";
            var status = Text(item, "status");
            var type = Text(item, "coreTypeKey");
            var code = item["itil"]?["resolutionCode"]?.GetValue<string>();
            Assert.NotNull(item["assignmentGroup"]);
            Assert.True(status == "new" || code is "rejected" or "cancelled" || item["assignee"] is not null, $"{what} is {status} without an assignee.");
            if (type != "task")
            {
                Assert.Equal(status is "resolved" or "closed", code is not null && !string.IsNullOrWhiteSpace(item["itil"]!["resolutionNotes"]?.GetValue<string>()));
            }

            if (type is "incident" or "problem" or "change")
            {
                Assert.False(string.IsNullOrEmpty(item["itil"]!["category"]?.GetValue<string>()), what);
                Assert.True((await DeskManager.GetJsonAsync<JsonArray>($"/api/v1/work-items/{Text(item, "id")}/configuration-items")).Count > 0, $"{what} isn't about any configuration item.");
            }
        }
    }

    [Fact]
    public async Task Configuration_items_agree_with_their_lifecycle_and_relationships()
    {
        _postgres.SkipIfUnavailable();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var summary in await AllPagesAsync(DeskManager, "/api/v1/cmdb/items"))
        {
            var item = await DeskManager.GetJsonAsync<JsonObject>($"/api/v1/cmdb/items/{Text(summary, "id")}");
            var name = Text(item, "name");
            var ext = item["ext"]!;
            DateOnly? On(string field) => ext[field]?.GetValue<string>() is { } date ? DateOnly.ParseExact(date, "yyyy-MM-dd") : null;
            var stage = Text(ext, "lifecycle_stage");
            Assert.True(
                Text(item, "status") switch
                {
                    "Active" => stage == "in_use",
                    "Inactive" => stage is "on_order" or "in_stock" or "in_maintenance",
                    _ => stage is "awaiting_disposal" or "disposed",
                },
                $"{name} is {Text(item, "status")} and {stage}.");
            Assert.Equal(Text(item, "status") == "Retired", On("retired_on") is not null);
            Assert.True(On("purchased_on") is not { } bought || (bought <= today && bought < On("warranty_expires_on") && !(On("in_service_on") < bought)), $"{name}: its dates don't follow each other.");
            Assert.True(On("in_service_on") is not { } since || (since <= today && !(On("retired_on") < since)), name);
            Assert.True(Text(item, "typeKey") != "certificate" || On("expires_on") > today, $"{name} has expired.");
            Assert.True(ext["is_virtual"]?.GetValue<bool>() != true || (ext["serial_number"] is null && ext["warranty_expires_on"] is null), $"{name} is virtual, so nobody bought it.");
            foreach (var field in new[] { "serial_number", "asset_tag", "ip_address", "mac_address", "phone_number" })
            {
                Assert.True(ext[field] is null || unique.Add($"{field} {Text(ext, field)}"), $"{name}: its {field} belongs to another item too.");
            }

            var related = (await DeskManager.GetJsonAsync<JsonArray>($"/api/v1/cmdb/items/{Text(summary, "id")}/relationships")).Select(r => $"{Text(r!, "direction")} {Text(r!, "kind")}").ToList();
            if (Text(item, "status") == "Retired")
            {
                Assert.True(related.Count == 0, $"{name} is retired but still related to something.");
            }
            else if (Text(item, "typeKey") is "business_service" or "application" or "database" or "server" or "hypervisor_host" or "cloud_resource" or "certificate" && stage == "in_use")
            {
                Assert.True(related.Count > 0, $"{name} isn't related to anything.");
                Assert.True(ext["is_virtual"]?.GetValue<bool>() != true || related.Contains("Outgoing HostedOn"), $"{name} is virtual but runs on no host.");
            }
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
        Assert.Equal(4, await CountAsync(root, "/api/v1/cmdb/commands"));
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
        var manager = new ApiClient(_http!, "2f0c7c52-8b0e-4f4e-9a53-000000000004", "itsm-desk-managers", claims: $"iss={Issuer};name=Morgan Manager");

        Assert.Equal(10, (await user.GetJsonAsync<JsonArray>("/api/v1/catalog")).Count);
        var mine = await manager.GetJsonAsync<JsonArray>("/api/v1/approvals/mine");
        Assert.Contains(mine, a => a!["item"]!["title"]!.GetValue<string>() == "Add a second VPN gateway");
        var pending = Assert.Single(mine, a => a!["item"]!["requester"]!["displayName"]!.GetValue<string>() == "Uma User")!;
        Assert.Equal("Access to an application", pending["item"]!["title"]!.GetValue<string>());
        Assert.Equal("Uma User", pending["item"]!["requester"]!["displayName"]!.GetValue<string>());
        Assert.Equal("Finance reporting", pending["item"]!["catalogRequest"]!["answers"]![0]!["text"]!.GetValue<string>());
        Assert.True(pending["approval"]!["canDecide"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Loads_only_once()
    {
        _postgres.SkipIfUnavailable();
        var loaded = (await WorkItemsAsync(DeskManager)).Count;

        using var restarted = WithSampleData(IntegrationFactory.Create(_postgres.ConnectionString!));
        using var http = restarted.CreateClient();

        Assert.Equal(loaded, (await WorkItemsAsync(new ApiClient(http, "qa-desk", "itsm-desk-managers"))).Count);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/ready", Ct)).StatusCode);
    }
}
