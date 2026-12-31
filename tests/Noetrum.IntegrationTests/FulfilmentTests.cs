using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;
using Noetrum.Persistence.Outbox;
using Noetrum.SharedKernel.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>A catalog item's tasks: opened one at a time once the request may start, and ended with it.</summary>
[Collection(OutboxTestGroup.Name)]
public sealed class FulfilmentTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";
    private static readonly object[] TwoTasks = [new { title = "Order it", description = "From stock if we can." }, new { title = "Hand it over" }];
    private static readonly object[] ManagerStage = [new { key = "manager", name = "Manager approval", source = "RequesterManager" }];
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public FulfilmentTests(PostgresFixture postgres)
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

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient ConfigAdmin => new(_http!, "cfg-admin", "itsm-config-admins");

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..20];

    private ApiClient User(string name, string? groups = null) => new(_http!, Unique(name), groups, claims: $"name={name}");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private async Task DispatchAsync()
    {
        var dispatcher = _factory!.Services.GetRequiredService<OutboxDispatcher>();
        for (var i = 0; i < 20 && await dispatcher.DispatchBatchAsync(Ct) > 0; i++)
        {
        }
    }

    private Task<HttpResponseMessage> CreateItemAsync(object item) => Root.PostAsync("/api/v1/catalog-items", new { key = Unique("item"), item });

    private async Task<WorkItemDto> RequestAsync(ApiClient requester, object item)
    {
        var created = await ReadAsync<CatalogItemDto>(await CreateItemAsync(item), HttpStatusCode.Created);
        var request = await ReadAsync<WorkItemDto>(await requester.PostAsync($"/api/v1/catalog/{created.Key}/requests", new { answers = new { size = "Large" } }), HttpStatusCode.Created);
        await DispatchAsync();
        return request;
    }

    private Task<FulfilmentDto> FulfilmentAsync(Guid id, ApiClient? who = null) => (who ?? DeskManager).GetJsonAsync<FulfilmentDto>($"{WorkItems}/{id}/fulfilment");

    private async Task<HttpResponseMessage> TryPatchAsync(Guid id, string patch)
    {
        var current = await DeskManager.GetAsync($"{WorkItems}/{id}");
        return await DeskManager.PatchAsync($"{WorkItems}/{id}", patch, current.Headers.ETag!.Tag);
    }

    private async Task PatchAsync(Guid id, string patch)
    {
        await ReadAsync<WorkItemDto>(await TryPatchAsync(id, patch), HttpStatusCode.OK);
        await DispatchAsync();
    }

    private static readonly object[] Size = [new { key = "size", label = "Size", type = "Text" }];

    [Fact]
    public async Task Tasks_open_one_after_another_and_the_last_one_leaves_a_note()
    {
        _postgres.SkipIfUnavailable();
        var requester = User("Rae");
        var request = await RequestAsync(requester, new { name = "Chair", priority = 2, questions = Size, tasks = TwoTasks });

        var started = await FulfilmentAsync(request.Id);
        Assert.Equal([FulfilmentStepStatus.Open, FulfilmentStepStatus.Waiting], started.Steps.Select(s => s.Status));
        Assert.Null(started.Steps[1].Task);
        var first = await DeskManager.GetJsonAsync<WorkItemDto>($"{WorkItems}/{started.Steps[0].Task!.Id}");
        Assert.Equal(("task", $"Order it ({request.Number})", "From stock if we can.", 2), (first.CoreTypeKey, first.Title, first.Description, first.Priority));

        await PatchAsync(first.Id, """{"status":"resolved"}""");
        var second = (await FulfilmentAsync(request.Id)).Steps[1];
        Assert.Equal(FulfilmentStepStatus.Open, second.Status);
        await PatchAsync(second.Task!.Id, """{"status":"resolved"}""");

        var done = await FulfilmentAsync(request.Id);
        Assert.All(done.Steps, s => Assert.Equal((FulfilmentStepStatus.Done, true), (s.Status, s.CompletedAt is not null)));
        async Task<string> TimelineAsync(ApiClient who) => (await who.GetJsonAsync<JsonNode>($"{WorkItems}/{request.Id}/timeline")).ToJsonString();
        var timeline = await TimelineAsync(DeskManager);
        Assert.Contains("All fulfilment tasks are done", timeline, StringComparison.Ordinal);
        Assert.DoesNotContain("All fulfilment tasks are done", await TimelineAsync(requester), StringComparison.Ordinal);

        // The requester hears about their request, not about each task.
        var told = (await requester.GetJsonAsync<NotificationPage>("/api/v1/me/notifications")).Items;
        Assert.Equal([(request.Id, NotificationKind.Received)], told.Select(n => (n.WorkItemId, n.Kind)));
    }

    [Fact]
    public async Task Handling_the_same_events_again_opens_nothing_twice()
    {
        _postgres.SkipIfUnavailable();
        var request = await RequestAsync(User("Rae"), new { name = "Lamp", questions = Size, tasks = TwoTasks });
        var before = await FulfilmentAsync(request.Id);

        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            // Events are delivered at least once.
            var outbox = scope.ServiceProvider.GetRequiredService<OutboxDbContext>();
            var ids = new[] { request.Id.ToString(), before.Steps[0].Task!.Id.ToString() };
            var again = PostgresFixture.Provider == DatabaseProvider.SqlServer
                ? await outbox.Database.ExecuteSqlAsync($"UPDATE outbox.messages SET processed_at = NULL WHERE JSON_VALUE(payload, '$.id') IN ({ids[0]}, {ids[1]})", Ct)
                : await outbox.Database.ExecuteSqlAsync($"UPDATE outbox.messages SET processed_at = NULL WHERE payload ->> 'id' = ANY({ids})", Ct);
            Assert.True(again >= 2);
        }

        await DispatchAsync();

        Assert.Equal(before.Steps.Select(s => (s.Status, s.Task?.Id)), (await FulfilmentAsync(request.Id)).Steps.Select(s => (s.Status, s.Task?.Id)));
    }

    [Fact]
    public async Task Nothing_opens_until_the_request_is_approved()
    {
        _postgres.SkipIfUnavailable();
        var policy = Unique("policy");
        await ReadAsync<ApprovalPolicyDto>(
            await Root.PostAsync("/api/v1/approval-policies", new { key = policy, name = "Manager approval", coreTypeKey = "service_request", stages = ManagerStage }), HttpStatusCode.Created);
        var (requester, manager) = (User("Rae"), User("Max"));
        Assert.Equal(HttpStatusCode.NoContent, (await Root.PutAsync($"/api/v1/people/{await requester.PersonIdAsync()}/manager", new { managerId = await manager.PersonIdAsync() })).StatusCode);
        var request = await RequestAsync(requester, new { name = "Server", approvalPolicyKey = policy, questions = Size, tasks = TwoTasks });
        Assert.All((await FulfilmentAsync(request.Id)).Steps, s => Assert.Equal(FulfilmentStepStatus.Waiting, s.Status));

        async Task ApproveAsync()
        {
            var approval = Assert.Single(await manager.GetJsonAsync<List<PendingApprovalDto>>("/api/v1/approvals/mine")).Approval;
            await ReadAsync<ApprovalDto>(await manager.PostAsync($"{WorkItems}/{request.Id}/approvals/{approval.Id}/decisions", new { verdict = "Approved" }), HttpStatusCode.OK);
            await DispatchAsync();
        }

        await ApproveAsync();
        var task = (await FulfilmentAsync(request.Id)).Steps[0].Task!;

        // Changing what was approved stops its tasks too, until it's approved again.
        await PatchAsync(request.Id, """{"businessJustification":"Something else entirely"}""");
        Assert.Equal(HttpStatusCode.BadRequest, (await TryPatchAsync(task.Id, """{"status":"resolved"}""")).StatusCode);
        await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{request.Id}/approvals", new { }), HttpStatusCode.Created);
        await ApproveAsync();
        await PatchAsync(task.Id, """{"status":"resolved"}""");
        Assert.Equal([FulfilmentStepStatus.Done, FulfilmentStepStatus.Open], (await FulfilmentAsync(request.Id)).Steps.Select(s => s.Status));
    }

    [Fact]
    public async Task Resolving_the_request_early_cancels_what_is_left_and_reopening_resumes_it()
    {
        _postgres.SkipIfUnavailable();
        var request = await RequestAsync(User("Rae"), new { name = "Desk", questions = Size, tasks = TwoTasks });
        var open = (await FulfilmentAsync(request.Id)).Steps[0].Task!;

        await PatchAsync(request.Id, """{"status":"resolved","resolutionCode":"cancelled"}""");
        Assert.All((await FulfilmentAsync(request.Id)).Steps, s => Assert.Equal(FulfilmentStepStatus.Cancelled, s.Status));
        Assert.Equal(StateCategory.Closed, (await DeskManager.GetJsonAsync<WorkItemDto>($"{WorkItems}/{open.Id}")).StateCategory);

        await PatchAsync(request.Id, """{"status":"in_progress"}""");
        var resumed = (await FulfilmentAsync(request.Id)).Steps;
        Assert.Equal([FulfilmentStepStatus.Open, FulfilmentStepStatus.Waiting], resumed.Select(s => s.Status));
        Assert.NotEqual(open.Id, resumed[0].Task!.Id);
    }

    [Fact]
    public async Task Whoever_can_read_a_task_sees_what_was_asked_for_but_nobody_else_does()
    {
        _postgres.SkipIfUnavailable();
        var requester = User("Rae");
        var request = await RequestAsync(requester, new { name = "Phone", questions = Size, tasks = TwoTasks });
        var task = (await FulfilmentAsync(request.Id)).Steps[0].Task!;

        // An agent who has the task but not the request.
        var agent = User("Ada", "itsm-agents");
        Assert.Equal(HttpStatusCode.NotFound, (await agent.GetAsync($"{WorkItems}/{task.Id}/fulfilment")).StatusCode);
        var agentId = await agent.PersonIdAsync();
        var group = (await ReadAsync<JsonObject>(await Root.PostAsync("/api/v1/groups", new { key = Unique("phones"), name = "Phones" }), HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        Assert.True((await Root.PutAsync($"/api/v1/groups/{group}/members/{agentId}", new { })).IsSuccessStatusCode);
        await PatchAsync(task.Id, $$"""{"assignmentGroupId":"{{group}}","assigneeId":"{{agentId}}"}""");
        var seen = await FulfilmentAsync(task.Id, agent);
        Assert.Equal((request.Number, false, "Large"), (seen.Request!.Number, seen.Request.CanRead, seen.Request.CatalogRequest.Answers.Single().Text));
        Assert.Equal(HttpStatusCode.NotFound, (await agent.GetAsync($"{WorkItems}/{request.Id}/fulfilment")).StatusCode);

        Assert.True((await FulfilmentAsync(request.Id, requester)).Request!.CanRead);
        Assert.Equal(HttpStatusCode.NotFound, (await User("Eve").GetAsync($"{WorkItems}/{request.Id}/fulfilment")).StatusCode);

        var other = await ReadAsync<WorkItemDto>(await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "Something else" }), HttpStatusCode.Created);
        var none = await FulfilmentAsync(other.Id);
        Assert.Null(none.Request);
        Assert.Empty(none.Steps);
    }

    [Fact]
    public async Task Requests_keep_the_tasks_they_were_submitted_with()
    {
        _postgres.SkipIfUnavailable();
        var item = await ReadAsync<CatalogItemDto>(await CreateItemAsync(new { name = "Badge", tasks = TwoTasks }), HttpStatusCode.Created);
        Assert.Equal(["Order it", "Hand it over"], item.Tasks.Select(t => t.Title));
        var request = await ReadAsync<WorkItemDto>(await User("Rae").PostAsync($"/api/v1/catalog/{item.Key}/requests", new { }), HttpStatusCode.Created);

        var url = $"/api/v1/catalog-items/{item.Key}";
        var saved = await ReadAsync<CatalogItemDto>(await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, url, new { name = "Badge" }, (await ConfigAdmin.GetAsync(url)).Headers.ETag!.Tag), HttpStatusCode.OK);
        Assert.Empty(saved.Tasks);
        Assert.Equal(2, (await FulfilmentAsync(request.Id)).Steps.Count);
    }

    [Fact]
    public async Task Bad_tasks_are_refused_by_position()
    {
        _postgres.SkipIfUnavailable();
        var refused = await CreateItemAsync(new
        {
            name = "Badge",
            tasks = new object[] { new { title = "Print it" }, new { title = " " }, new { title = "Post it", assignmentGroupId = Guid.NewGuid() } },
        });
        var errors = (await ReadAsync<JsonObject>(refused, HttpStatusCode.BadRequest))["errors"]!.AsObject().Select(e => e.Key).ToList();
        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => e.Contains("tasks[1]", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("tasks[2].assignmentGroupId", StringComparison.Ordinal));

        var many = Enumerable.Range(1, CatalogItem.MaxTasks + 1).Select(i => new { title = $"Step {i}" });
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateItemAsync(new { name = "Badge", tasks = many })).StatusCode);
    }
}
