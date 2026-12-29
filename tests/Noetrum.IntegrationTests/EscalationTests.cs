using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Client;
using Noetrum.Connectors.Core;
using Noetrum.Connectors.Jira;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Testing;
using CreatedKey = Noetrum.Modules.Integrations.CreatedApiKeyDto;

namespace Noetrum.IntegrationTests;

/// <summary>Sending work items to another team's tracker, and the Jira connector that delivers them, against the real API with a stand-in for Jira.</summary>
public sealed class EscalationTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";
    private const string Delivery = "/api/v1/escalations";

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));

    public EscalationTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString).WithServices(services => services.AddSingleton<TimeProvider>(_time));
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient DeskManager => new(_http!, "esc-desk", "itsm-desk-managers");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private static async Task ExpectAsync(HttpStatusCode expected, Task<HttpResponseMessage> request)
    {
        var response = await request;
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
    }

    private async Task<WorkItemDto> CreateItemAsync(string title = "VPN down") =>
        await ReadAsync<WorkItemDto>(await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title, description = "Private details" }));

    private async Task<EscalationDto> SendAsync(Guid workItemId, Guid destinationId, string title = "Please check the gateway") =>
        await ReadAsync<EscalationDto>(await DeskManager.PostAsync($"{WorkItems}/{workItemId}/escalations", new { destinationId, title, description = "It drops at nine." }));

    private async Task<EscalationDto> OnlyEscalationAsync(Guid workItemId) =>
        Assert.Single(await DeskManager.GetJsonAsync<List<EscalationDto>>($"{WorkItems}/{workItemId}/escalations"));

    private async Task<List<string>> NotesAsync(Guid workItemId)
    {
        var timeline = await DeskManager.GetJsonAsync<JsonObject>($"{WorkItems}/{workItemId}/timeline");
        return [.. timeline["items"]!.AsArray().Select(e => (string?)e!["note"]?["body"]).OfType<string>()];
    }

    /// <summary>A client that may only deliver escalations, calling with its key.</summary>
    private async Task<HttpClient> DelivererAsync(string prefix)
    {
        var clientId = $"{prefix}-{Guid.NewGuid():N}"[..20];
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "escalations.deliver");
        await ReadAsync<JsonObject>(await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" }));
        var key = (await ReadAsync<CreatedKey>(await Root.PostAsync($"/api/v1/integrations/clients/{clientId}/api-keys", new { name = "Jira", expiresAt = _time.GetUtcNow().AddDays(90) }))).Key;
        var client = _factory!.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    private static async Task<List<EscalationDestinationDto>> OfferAsync(HttpClient deliverer, params (string Key, string Name)[] destinations) =>
        await ReadAsync<List<EscalationDestinationDto>>(await deliverer.PutAsJsonAsync($"{Delivery}/destinations", new { destinations = destinations.Select(d => new { key = d.Key, name = d.Name }) }, Ct));

    private static object Issue(string status = "Open", string state = "ToDo", string url = "https://jira.example.com/browse/NET-1") => new { issueId = "1", key = "NET-1", url, status, state };

    [Fact]
    public async Task Only_people_who_may_escalate_the_item_can_send_it()
    {
        _postgres.SkipIfUnavailable();
        using var deliverer = await DelivererAsync("who");
        var destination = Assert.Single(await OfferAsync(deliverer, ("a", "Team A")));
        var requester = new ApiClient(_http!, "esc-requester");
        var item = await ReadAsync<WorkItemDto>(await requester.PostAsync(WorkItems, new { typeKey = "incident", title = "Mine" }));
        var url = $"{WorkItems}/{item.Id}/escalations";
        var request = new { destinationId = destination.Id, title = "T", description = "D" };

        await ExpectAsync(HttpStatusCode.Forbidden, requester.PostAsync(url, request));
        await ExpectAsync(HttpStatusCode.Forbidden, requester.GetAsync(url));

        // An agent, but the item isn't assigned to them or their group.
        var agent = new ApiClient(_http!, "esc-agent", "itsm-agents");
        await ExpectAsync(HttpStatusCode.NotFound, agent.PostAsync(url, request));
        await ExpectAsync(HttpStatusCode.NotFound, agent.GetAsync(url));

        var sent = await SendAsync(item.Id, destination.Id);
        Assert.Equal((EscalationStatus.Pending, "Team A", null), (sent.Status, sent.Destination, sent.Issue));
        await ExpectAsync(HttpStatusCode.NotFound, agent.PostAsync($"{url}/{sent.Id}/cancel", new { }));

        // The integration never sees the work item itself.
        Assert.Equal(HttpStatusCode.Forbidden, (await deliverer.GetAsync($"{WorkItems}/{item.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deliverer.GetAsync(url, Ct)).StatusCode);
    }

    [Fact]
    public async Task Requests_are_checked_and_not_sent_twice()
    {
        _postgres.SkipIfUnavailable();
        using var deliverer = await DelivererAsync("checks");
        var offered = await OfferAsync(deliverer, ("a", "Team A"), ("b", "Team B"));
        var (a, b) = (offered[0].Id, offered[1].Id);
        var item = await CreateItemAsync();
        var url = $"{WorkItems}/{item.Id}/escalations";

        await ExpectAsync(HttpStatusCode.BadRequest, DeskManager.PostAsync(url, new { destinationId = a, title = " " }));
        await ExpectAsync(HttpStatusCode.BadRequest, DeskManager.PostAsync(url, new { destinationId = a, title = "T", description = new string('x', Escalation.DescriptionMaxLength + 1) }));
        await ExpectAsync(HttpStatusCode.BadRequest, DeskManager.PostAsync(url, new { destinationId = Guid.NewGuid(), title = "T" }));

        var first = await SendAsync(item.Id, a, "Two\r\nlines");
        Assert.Equal("Two lines", first.Title);
        await ExpectAsync(HttpStatusCode.Conflict, DeskManager.PostAsync(url, new { destinationId = a, title = "T" }));
        await SendAsync(item.Id, b);

        // Withdrawn: nothing is waiting, so it can be sent again.
        Assert.Equal(EscalationStatus.Cancelled, (await ReadAsync<EscalationDto>(await DeskManager.PostAsync($"{url}/{first.Id}/cancel", new { }))).Status);
        await ExpectAsync(HttpStatusCode.Conflict, DeskManager.PostAsync($"{url}/{first.Id}/cancel", new { }));
        await SendAsync(item.Id, a);

        // A destination that's no longer offered can't be chosen, and nothing more is delivered to it.
        await OfferAsync(deliverer, ("b", "Team B, renamed"));
        var names = (await DeskManager.GetJsonAsync<List<EscalationDestinationDto>>("/api/v1/escalation-destinations")).ToDictionary(d => d.Id, d => d.Name);
        Assert.False(names.ContainsKey(a));
        Assert.Equal("Team B, renamed", names[b]);
        Assert.Equal("b", Assert.Single((await deliverer.GetFromJsonAsync<List<PendingEscalationDto>>($"{Delivery}/pending", ApiClient.Json, Ct))!).DestinationKey);
    }

    [Fact]
    public async Task Integrations_reach_only_their_own_escalations()
    {
        _postgres.SkipIfUnavailable();
        using var mine = await DelivererAsync("mine");
        using var other = await DelivererAsync("other");
        var destination = Assert.Single(await OfferAsync(mine, ("a", "Mine")));
        await OfferAsync(other, ("a", "Other"));
        var escalation = await SendAsync((await CreateItemAsync()).Id, destination.Id);

        Assert.Empty((await other.GetFromJsonAsync<List<PendingEscalationDto>>($"{Delivery}/pending", ApiClient.Json, Ct))!);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"{Delivery}/{escalation.Id}/issue", Issue(), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"{Delivery}/{escalation.Id}/failure", new { problem = "No" }, Ct)).StatusCode);

        // People can't deliver, whatever their role.
        await ExpectAsync(HttpStatusCode.Forbidden, Root.GetAsync($"{Delivery}/pending"));

        Assert.Equal(HttpStatusCode.BadRequest, (await mine.PutAsJsonAsync($"{Delivery}/{escalation.Id}/issue", Issue(url: "javascript:alert(1)"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await mine.PutAsJsonAsync($"{Delivery}/{escalation.Id}/issue", Issue(url: "http://jira.example.com/browse/NET-1"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await mine.PutAsJsonAsync($"{Delivery}/{escalation.Id}/issue", Issue(), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await mine.PostAsJsonAsync($"{Delivery}/{escalation.Id}/failure", new { problem = "No" }, Ct)).StatusCode);
        Assert.Empty((await other.GetFromJsonAsync<TrackedEscalationPage>($"{Delivery}/tracked", ApiClient.Json, Ct))!.Items);
        Assert.Single((await mine.GetFromJsonAsync<TrackedEscalationPage>($"{Delivery}/tracked", ApiClient.Json, Ct))!.Items);
    }

    [Fact]
    public async Task Finished_issues_are_watched_for_a_while()
    {
        _postgres.SkipIfUnavailable();
        using var deliverer = await DelivererAsync("watch");
        var destination = Assert.Single(await OfferAsync(deliverer, ("a", "Team A")));
        var item = await CreateItemAsync();
        var escalation = await SendAsync(item.Id, destination.Id);
        async Task ReportAsync(object issue) => Assert.Equal(HttpStatusCode.NoContent, (await deliverer.PutAsJsonAsync($"{Delivery}/{escalation.Id}/issue", issue, Ct)).StatusCode);
        async Task<int> TrackedAsync() => (await deliverer.GetFromJsonAsync<TrackedEscalationPage>($"{Delivery}/tracked", ApiClient.Json, Ct))!.Items.Count;

        await ReportAsync(Issue());
        _time.Advance(TimeSpan.FromDays(40));
        Assert.Equal(1, await TrackedAsync());

        // Reported twice, but there's one note about it.
        await ReportAsync(Issue("Closed", "Done"));
        await ReportAsync(Issue("Closed", "Done"));
        Assert.Equal(["NET-1 at Team A is finished: Closed."], await NotesAsync(item.Id));
        _time.Advance(TimeSpan.FromDays(29));
        Assert.Equal(1, await TrackedAsync());
        _time.Advance(TimeSpan.FromDays(2));
        Assert.Equal(0, await TrackedAsync());
    }

    [Fact]
    public async Task The_jira_connector_makes_one_issue_and_follows_it()
    {
        _postgres.SkipIfUnavailable();
        using var api = await DelivererAsync("jira");
        using var jira = new FakeJira();
        var options = Options.Create(new JiraOptions
        {
            Url = new Uri("https://example.atlassian.net"),
            Email = "bot@example.com",
            ApiToken = "t",
            WebUrl = new Uri("https://itsm.example.com"),
            Destinations = { new DestinationOptions { Key = "net", Name = "Network (Jira)", Project = "NET" } },
        });
        var unreported = new UnreportedIssues();
        var relay = new EscalationRelay(
            NoetrumClientFactory.Create(new NoetrumClientOptions { BaseUrl = _factory!.ClientOptions.BaseAddress, Token = _ => ValueTask.FromResult(api.DefaultRequestHeaders.Authorization!.Parameter!) }, api),
            new JiraClient(jira, options, TimeProvider.System, NullLogger<JiraClient>.Instance),
            unreported, options, Options.Create(new NoetrumOptions()), NullLogger<EscalationRelay>.Instance);

        await relay.OfferAsync(Ct);
        var destination = (await DeskManager.GetJsonAsync<List<EscalationDestinationDto>>("/api/v1/escalation-destinations")).Single(d => d.Name == "Network (Jira)");
        var item = await CreateItemAsync();
        var escalation = await SendAsync(item.Id, destination.Id);

        // The issue is made, but looking it up fails. The next run doesn't make another, though search can't find it yet.
        jira.FailLookups = true;
        await Assert.ThrowsAsync<JiraUnavailableException>(() => relay.DeliverAsync(Ct));
        Assert.Equal(EscalationStatus.Pending, (await OnlyEscalationAsync(item.Id)).Status);
        jira.FailLookups = false;
        Assert.Equal(1, await relay.DeliverAsync(Ct));
        Assert.Empty(unreported.Ids);

        var fields = Assert.Single(jira.Created);
        Assert.Equal("Please check the gateway", (string)fields["summary"]!);
        Assert.Contains(EscalationRelay.LabelFor(escalation.Id), fields["labels"]!.AsArray().Select(l => (string)l!));
        var text = fields.ToJsonString();
        Assert.Contains("It drops at nine.", text, StringComparison.Ordinal);
        Assert.Contains($"https://itsm.example.com/work-items/{item.Id}", text, StringComparison.Ordinal);
        Assert.Contains(item.Number, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Private details", text, StringComparison.Ordinal);

        var sent = await OnlyEscalationAsync(item.Id);
        Assert.Equal((EscalationStatus.Sent, "NET-1", "https://example.atlassian.net/browse/NET-1", "To Do", EscalatedIssueState.ToDo),
            (sent.Status, sent.Issue!.Key, sent.Issue.Url, sent.Issue.Status, sent.Issue.State));

        // An issue made by an earlier run that was cut off is found by its label.
        var second = await CreateItemAsync("Another");
        var cutOff = await SendAsync(second.Id, destination.Id);
        jira.Labels[EscalationRelay.LabelFor(cutOff.Id)] = "1";
        Assert.Equal(1, await relay.DeliverAsync(Ct));
        Assert.Single(jira.Created);
        jira.Labels.Clear();

        Assert.Equal(0, await relay.RefreshAsync(Ct));
        jira.Status = ("Done", "done");
        Assert.Equal(2, await relay.RefreshAsync(Ct));
        Assert.Equal(EscalatedIssueState.Done, (await OnlyEscalationAsync(item.Id)).Issue!.State);
        Assert.Equal(["NET-1 at Network (Jira) is finished: Done."], await NotesAsync(item.Id));

        // Deleted in Jira: what was known about it stays.
        jira.Status = null;
        Assert.Equal(2, await relay.RefreshAsync(Ct));
        Assert.Equal(0, await relay.RefreshAsync(Ct));
        var gone = (await OnlyEscalationAsync(item.Id)).Issue!;
        Assert.Equal(("NET-1", "Done", EscalatedIssueState.Missing), (gone.Key, gone.Status, gone.State));

        // Refused: the sender is told why, in Jira's words.
        jira.Refusal = "components: Component/s is required.";
        var refused = await CreateItemAsync("Refused");
        await SendAsync(refused.Id, destination.Id);
        Assert.Equal(1, await relay.DeliverAsync(Ct));
        Assert.Equal(0, await relay.DeliverAsync(Ct));
        var failed = await OnlyEscalationAsync(refused.Id);
        Assert.Equal((EscalationStatus.Failed, "components: Component/s is required."), (failed.Status, failed.Problem));
        Assert.Equal(["This couldn't be sent to Network (Jira): components: Component/s is required."], await NotesAsync(refused.Id));
    }

    /// <summary>A Jira with at most one issue, NET-1. Search doesn't find new issues by itself, like the real one in the first seconds.</summary>
    private sealed class FakeJira : HttpMessageHandler, IHttpClientFactory
    {
        public List<JsonNode> Created { get; } = [];

        public Dictionary<string, string> Labels { get; } = [];

        /// <summary>Null when the issue is deleted.</summary>
        public (string Name, string Category)? Status { get; set; } = ("To Do", "new");

        public bool FailLookups { get; set; }

        public string? Refusal { get; set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/rest/api/3/myself":
                    return Json(HttpStatusCode.OK, new JsonObject { ["accountId"] = "a" });
                case "/rest/api/3/search/jql":
                    return Json(HttpStatusCode.OK, Issues(Labels.Keys.Any(l => ((string)body!["jql"]!).Contains(l, StringComparison.Ordinal))));
                case "/rest/api/3/issue/bulkfetch":
                    return FailLookups ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Json(HttpStatusCode.OK, Issues(true));
                case "/rest/api/3/issue" when Refusal is not null:
                    return Json(HttpStatusCode.BadRequest, new JsonObject { ["errorMessages"] = new JsonArray(Refusal) });
                case "/rest/api/3/issue":
                    Created.Add(body!["fields"]!);
                    return Json(HttpStatusCode.Created, new JsonObject { ["id"] = "1", ["key"] = "NET-1" });
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private JsonObject Issues(bool found) => new()
        {
            ["issues"] = found && Status is { } status
                ? new JsonArray(new JsonObject
                {
                    ["id"] = "1",
                    ["key"] = "NET-1",
                    ["fields"] = new JsonObject { ["status"] = new JsonObject { ["name"] = status.Name, ["statusCategory"] = new JsonObject { ["key"] = status.Category } } },
                })
                : [],
        };

        private static HttpResponseMessage Json(HttpStatusCode status, JsonObject body) => new(status) { Content = JsonContent.Create(body) };
    }
}
