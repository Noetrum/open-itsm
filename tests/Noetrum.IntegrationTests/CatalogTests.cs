using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.Access;
using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.Outbox;
using Noetrum.SharedKernel.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// The service catalog end to end: managing items, requesting them with answers, and approval by the requester's
/// manager before work starts.
/// </summary>
[Collection(OutboxTestGroup.Name)]
public sealed class CatalogTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Items = "/api/v1/catalog-items";
    private const string Policies = "/api/v1/approval-policies";
    private const string WorkItems = "/api/v1/work-items";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public CatalogTests(PostgresFixture postgres)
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

    private ApiClient PolicyAdmin => new(_http!, "catalog-policy-admin");

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..20];

    private ApiClient User(string name, string? groups = null) => new(_http!, Unique(name), groups, claims: $"name={name}");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private static async Task RefusedAsync(HttpResponseMessage response, HttpStatusCode expected, string because)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {body}");
        Assert.Contains(because, body, StringComparison.Ordinal);
    }

    private async Task DispatchAsync()
    {
        var dispatcher = _factory!.Services.GetRequiredService<OutboxDispatcher>();
        for (var i = 0; i < 20 && await dispatcher.DispatchBatchAsync(Ct) > 0; i++)
        {
        }
    }

    /// <summary>A request policy with one stage given by the requester's manager.</summary>
    private async Task<string> ManagerPolicyAsync(object[]? stages = null)
    {
        if (!(await PolicyAdmin.GetJsonAsync<MeResponse>("/api/v1/me")).Roles.Contains("approval_admin"))
        {
            var personId = await PolicyAdmin.PersonIdAsync();
            await ReadAsync<JsonObject>(await Root.PostAsync("/api/v1/role-assignments", new { roleKey = "approval_admin", personId, expiresAt = DateTimeOffset.UtcNow.AddDays(1) }), HttpStatusCode.Created);
        }

        var key = Unique("policy");
        await ReadAsync<ApprovalPolicyDto>(
            await PolicyAdmin.PostAsync(Policies, new { key, name = "Manager approval", coreTypeKey = "service_request", stages = stages ?? ManagerStage }), HttpStatusCode.Created);
        return key;
    }

    private static readonly string[] Models = ["Standard", "Performance"];
    private static readonly string[] Performance = ["Performance"];
    private static readonly object[] Sites = [new { key = "oslo", label = "Oslo" }];
    private static readonly object[] TwoManagerStages =
        [new { key = "manager", name = "Manager approval", source = "RequesterManager" }, new { key = "senior", name = "Senior approval", source = "RequesterManager" }];

    private static readonly object[] ManagerStage = [new { key = "manager", name = "Manager approval", source = "RequesterManager" }];

    private async Task<CatalogItemDto> ItemAsync(object item) =>
        await ReadAsync<CatalogItemDto>(await ConfigAdmin.PostAsync(Items, new { key = Unique("item"), item }), HttpStatusCode.Created);

    private static Task<HttpResponseMessage> SubmitAsync(ApiClient who, string item, object? body = null) => who.PostAsync($"/api/v1/catalog/{item}/requests", body ?? new { });

    private async Task SetManagerAsync(Guid person, Guid? manager) =>
        Assert.Equal(HttpStatusCode.NoContent, (await Root.PutAsync($"/api/v1/people/{person}/manager", new { managerId = manager })).StatusCode);

    /// <summary>A requester with nothing but self-service, and their manager, who has no role either.</summary>
    private async Task<(ApiClient Requester, Guid RequesterId, ApiClient Manager, Guid ManagerId)> TeamAsync()
    {
        var requester = User("Rae");
        var manager = User("Max");
        var (requesterId, managerId) = (await requester.PersonIdAsync(), await manager.PersonIdAsync());
        await SetManagerAsync(requesterId, managerId);
        return (requester, requesterId, manager, managerId);
    }

    private async Task<HttpResponseMessage> StartWorkAsync(Guid id)
    {
        var current = await DeskManager.GetAsync($"{WorkItems}/{id}");
        return await DeskManager.PatchAsync($"{WorkItems}/{id}", """{"status":"in_progress"}""", current.Headers.ETag!.Tag);
    }

    [Fact]
    public async Task Requesting_an_item_creates_a_request_with_the_answers()
    {
        _postgres.SkipIfUnavailable();
        var item = await ItemAsync(new
        {
            name = "Laptop",
            category = "hardware",
            priority = 2,
            requiresJustification = true,
            questions = new object[]
            {
                new { key = "model", label = "Model", type = "Choice", required = true, options = Models },
                new { key = "why", label = "Why performance?", type = "Text", required = true, showWhen = new { question = "model", anyOf = Performance } },
                new { key = "buddy", label = "Who can help set it up?", type = "Person" },
            },
        });
        var requester = User("Rae");

        var offer = Assert.Single(await requester.GetJsonAsync<List<CatalogOfferDto>>("/api/v1/catalog"), o => o.Key == item.Key);
        Assert.Equal(("Hardware", false), (offer.CategoryLabel, offer.NeedsApproval));

        await RefusedAsync(await SubmitAsync(requester, item.Key, new { answers = new { model = "Performance" } }), HttpStatusCode.BadRequest, "Why performance? is required");
        await RefusedAsync(await SubmitAsync(requester, item.Key, new { answers = new { model = "Standard" } }), HttpStatusCode.BadRequest, "businessJustification");

        var created = await ReadAsync<WorkItemDto>(
            await SubmitAsync(requester, item.Key, new { answers = new { model = "Standard", why = "dropped", buddy = "Sam Smith" }, businessJustification = "New starter" }), HttpStatusCode.Created);
        Assert.Equal(("Laptop", "service_request", 2, StateCategory.New), (created.Title, created.CoreTypeKey, created.Priority, created.StateCategory));
        var read = await requester.GetJsonAsync<WorkItemDto>($"{WorkItems}/{created.Id}");
        Assert.Equal((item.Key, "Laptop"), (read.CatalogRequest!.ItemKey, read.CatalogRequest.ItemName));
        Assert.Equal([("Model", "Standard"), ("Who can help set it up?", "Sam Smith")], read.CatalogRequest.Answers.Select(a => (a.Label, a.Text)));

        // Without a policy work can start right away, and the answers survive the item.
        Assert.Equal(HttpStatusCode.OK, (await StartWorkAsync(created.Id)).StatusCode);
        var etag = (await ConfigAdmin.GetAsync($"{Items}/{item.Key}")).Headers.ETag!.Tag;
        Assert.Equal(HttpStatusCode.NoContent, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, $"{Items}/{item.Key}", null, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SubmitAsync(requester, item.Key)).StatusCode);
        Assert.Equal(2, (await requester.GetJsonAsync<WorkItemDto>($"{WorkItems}/{created.Id}")).CatalogRequest!.Answers.Count);
    }

    [Fact]
    public async Task People_can_be_named_by_id_only_with_directory_access()
    {
        _postgres.SkipIfUnavailable();
        var item = await ItemAsync(new { name = "Shared mailbox", questions = new object[] { new { key = "owner", label = "Owner", type = "Person", required = true } } });
        var ownerId = await User("Olu").PersonIdAsync();
        var body = new { answers = new { owner = ownerId } };

        // The same message whether or not the person exists, so ids can't be probed.
        await RefusedAsync(await SubmitAsync(User("Rae"), item.Key, body), HttpStatusCode.BadRequest, "Owner must be an active person");
        await RefusedAsync(await SubmitAsync(DeskManager, item.Key, new { answers = new { owner = Guid.NewGuid() } }), HttpStatusCode.BadRequest, "Owner must be an active person");
        var created = await ReadAsync<WorkItemDto>(await SubmitAsync(DeskManager, item.Key, body), HttpStatusCode.Created);
        Assert.Equal("Olu", (await DeskManager.GetJsonAsync<WorkItemDto>($"{WorkItems}/{created.Id}")).CatalogRequest!.Answers.Single().Text);
    }

    [Fact]
    public async Task The_requesters_manager_approves_before_work_starts_without_any_role()
    {
        _postgres.SkipIfUnavailable();
        var item = await ItemAsync(new { name = "Finance access", approvalPolicyKey = await ManagerPolicyAsync(), questions = new object[] { new { key = "system", label = "System", type = "Text", required = true } } });
        var (requester, _, manager, managerId) = await TeamAsync();
        var request = await ReadAsync<WorkItemDto>(await SubmitAsync(requester, item.Key, new { answers = new { system = "Ledger" }, businessJustification = "Audit" }), HttpStatusCode.Created);
        await RefusedAsync(await StartWorkAsync(request.Id), HttpStatusCode.BadRequest, "needs approval before work starts");

        var pending = Assert.Single(await manager.GetJsonAsync<List<PendingApprovalDto>>("/api/v1/approvals/mine"));
        Assert.Equal((request.Id, "Finance access", "Audit"), (pending.Item.Id, pending.Item.Title, pending.Item.BusinessJustification));
        Assert.Equal("Ledger", pending.Item.CatalogRequest!.Answers.Single().Text);
        Assert.Equal(managerId, pending.Approval.Stages.Single().Approvers.Single().Id);
        await DispatchAsync();
        Assert.Contains((await manager.GetJsonAsync<NotificationPage>("/api/v1/me/notifications")).Items, n => n.WorkItemId == request.Id && n.Kind == NotificationKind.ApprovalRequested);

        // Approving is all it gives them: neither the item nor anyone else's decision.
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"{WorkItems}/{request.Id}")).StatusCode);
        var decisions = $"{WorkItems}/{request.Id}/approvals/{pending.Approval.Id}/decisions";
        Assert.Equal(HttpStatusCode.NotFound, (await User("Eve").PostAsync(decisions, new { verdict = "Approved" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await requester.PostAsync(decisions, new { verdict = "Approved" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DeskManager.PostAsync(decisions, new { verdict = "Approved" })).StatusCode);

        var approved = await ReadAsync<ApprovalDto>(await manager.PostAsync(decisions, new { verdict = "Approved" }), HttpStatusCode.OK);
        Assert.Equal(ApprovalStatus.Approved, approved.Status);
        Assert.Equal(HttpStatusCode.OK, (await StartWorkAsync(request.Id)).StatusCode);
    }

    [Fact]
    public async Task Without_an_uninvolved_manager_nothing_is_created()
    {
        _postgres.SkipIfUnavailable();
        var item = await ItemAsync(new { name = "Admin rights", approvalPolicyKey = await ManagerPolicyAsync() });
        var alone = User("Ann");
        var aloneId = await alone.PersonIdAsync();
        await RefusedAsync(await SubmitAsync(alone, item.Key), HttpStatusCode.BadRequest, "none is recorded for them");
        Assert.Empty((await alone.GetJsonAsync<JsonObject>(WorkItems))["items"]!.AsArray());

        // A manager asking for someone in their team can't approve it: their own manager is asked instead.
        var boss = new ApiClient(_http!, Unique("Bo"), "itsm-desk-managers", claims: "name=Bo");
        var bossId = await boss.PersonIdAsync();
        await SetManagerAsync(aloneId, bossId);
        await RefusedAsync(await SubmitAsync(boss, item.Key, new { requestedForId = aloneId }), HttpStatusCode.BadRequest, "has no manager recorded to ask instead");
        var director = User("Di");
        await SetManagerAsync(bossId, await director.PersonIdAsync());
        await ReadAsync<WorkItemDto>(await SubmitAsync(boss, item.Key, new { requestedForId = aloneId }), HttpStatusCode.Created);
        Assert.Single(await director.GetJsonAsync<List<PendingApprovalDto>>("/api/v1/approvals/mine"));
        Assert.Empty(await boss.GetJsonAsync<List<PendingApprovalDto>>("/api/v1/approvals/mine"));
    }

    [Fact]
    public async Task Changing_what_was_approved_voids_the_approval()
    {
        _postgres.SkipIfUnavailable();
        var item = await ItemAsync(new { name = "Server access", approvalPolicyKey = await ManagerPolicyAsync() });
        var (requester, _, manager, _) = await TeamAsync();
        var request = await ReadAsync<WorkItemDto>(await SubmitAsync(requester, item.Key, new { businessJustification = "Read the logs" }), HttpStatusCode.Created);
        var approval = Assert.Single(await manager.GetJsonAsync<List<PendingApprovalDto>>("/api/v1/approvals/mine")).Approval;
        await ReadAsync<ApprovalDto>(await manager.PostAsync($"{WorkItems}/{request.Id}/approvals/{approval.Id}/decisions", new { verdict = "Approved" }), HttpStatusCode.OK);

        var current = await DeskManager.GetAsync($"{WorkItems}/{request.Id}");
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync($"{WorkItems}/{request.Id}", """{"businessJustification":"Change the logs"}""", current.Headers.ETag!.Tag)).StatusCode);
        await RefusedAsync(await StartWorkAsync(request.Id), HttpStatusCode.BadRequest, "needs approval before work starts");

        // The desk asks again, and the manager decides on the request as it is now.
        await ReadAsync<ApprovalDto>(await DeskManager.PostAsync($"{WorkItems}/{request.Id}/approvals", new { }), HttpStatusCode.Created);
        Assert.Equal("Change the logs", Assert.Single(await manager.GetJsonAsync<List<PendingApprovalDto>>("/api/v1/approvals/mine")).Item.BusinessJustification);
    }

    [Fact]
    public async Task A_policy_in_use_stays_and_taking_it_off_an_item_needs_approvals_manage()
    {
        _postgres.SkipIfUnavailable();
        var policy = await ManagerPolicyAsync();
        var item = await ItemAsync(new { name = "Root access", approvalPolicyKey = policy });
        var (requester, _, _, _) = await TeamAsync();
        var request = await ReadAsync<WorkItemDto>(await SubmitAsync(requester, item.Key), HttpStatusCode.Created);

        async Task<string> TagAsync(ApiClient who, string url) => (await who.GetAsync(url)).Headers.ETag!.Tag;
        async Task<HttpResponseMessage> PolicyAsync(HttpMethod method, object? body = null) =>
            await PolicyAdmin.SendIfMatchAsync(method, $"{Policies}/{policy}", body, await TagAsync(PolicyAdmin, $"{Policies}/{policy}"));
        async Task<HttpResponseMessage> SaveAsync(ApiClient who, object body) => await who.SendIfMatchAsync(HttpMethod.Put, $"{Items}/{item.Key}", body, await TagAsync(ConfigAdmin, $"{Items}/{item.Key}"));

        Assert.Equal(HttpStatusCode.Conflict, (await PolicyAsync(HttpMethod.Delete)).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await PolicyAsync(HttpMethod.Put, new { name = "Manager approval", isActive = false, stages = ManagerStage })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(ConfigAdmin, new { name = "Root access!", approvalPolicyKey = policy })).StatusCode);
        await RefusedAsync(await SaveAsync(ConfigAdmin, new { name = "Root access" }), HttpStatusCode.Forbidden, "approvals.manage");
        await RefusedAsync(await SaveAsync(ConfigAdmin, new { name = "Root access", approvalPolicyKey = await ManagerPolicyAsync() }), HttpStatusCode.Forbidden, "approvals.manage");
        // Nor by deleting it, to create it again without one.
        await RefusedAsync(await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, $"{Items}/{item.Key}", null, await TagAsync(ConfigAdmin, $"{Items}/{item.Key}")), HttpStatusCode.Forbidden, "approvals.manage");
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(Root, new { name = "Root access" })).StatusCode);

        // The open request still needs the approval it was submitted under, so its policy can't be deleted yet.
        await RefusedAsync(await StartWorkAsync(request.Id), HttpStatusCode.BadRequest, "needs approval before work starts");
        Assert.Equal(HttpStatusCode.Conflict, (await PolicyAsync(HttpMethod.Delete)).StatusCode);
    }

    [Fact]
    public async Task A_second_manager_stage_goes_up_a_level_and_one_person_never_blocks_both()
    {
        _postgres.SkipIfUnavailable();
        var policy = await ManagerPolicyAsync(TwoManagerStages);
        var item = await ItemAsync(new { name = "Data export", approvalPolicyKey = policy });
        var (requester, _, _, managerId) = await TeamAsync();
        await RefusedAsync(await SubmitAsync(requester, item.Key), HttpStatusCode.BadRequest, "already gives another stage");

        var directorId = await User("Di").PersonIdAsync();
        await SetManagerAsync(managerId, directorId);
        var request = await ReadAsync<WorkItemDto>(await SubmitAsync(requester, item.Key), HttpStatusCode.Created);
        var approval = Assert.Single(await DeskManager.GetJsonAsync<List<ApprovalDto>>($"{WorkItems}/{request.Id}/approvals"));
        Assert.Equal([managerId, directorId], approval.Stages.Select(s => s.Approvers.Single().Id));

        // A named person who is also the manager can't give both stages.
        var both = await ItemAsync(new
        {
            name = "Data import",
            approvalPolicyKey = await ManagerPolicyAsync([ManagerStage[0], new { key = "owner", name = "Owner", source = "Person", personId = managerId }]),
        });
        await RefusedAsync(await SubmitAsync(requester, both.Key), HttpStatusCode.BadRequest, "No one is left to give Owner");
    }

    [Fact]
    public async Task Closing_a_request_withdraws_its_waiting_approval()
    {
        _postgres.SkipIfUnavailable();
        var item = await ItemAsync(new { name = "Parking space", approvalPolicyKey = await ManagerPolicyAsync() });
        var (requester, _, manager, _) = await TeamAsync();
        var request = await ReadAsync<WorkItemDto>(await SubmitAsync(requester, item.Key), HttpStatusCode.Created);
        Assert.Single(await manager.GetJsonAsync<List<PendingApprovalDto>>("/api/v1/approvals/mine"));

        var current = await DeskManager.GetAsync($"{WorkItems}/{request.Id}");
        var closed = await DeskManager.PatchAsync($"{WorkItems}/{request.Id}", """{"status":"closed","resolutionCode":"cancelled"}""", current.Headers.ETag!.Tag);
        Assert.True(closed.StatusCode == HttpStatusCode.OK, await closed.Content.ReadAsStringAsync(Ct));
        Assert.Empty(await manager.GetJsonAsync<List<PendingApprovalDto>>("/api/v1/approvals/mine"));
        Assert.Equal(ApprovalStatus.Cancelled, Assert.Single(await DeskManager.GetJsonAsync<List<ApprovalDto>>($"{WorkItems}/{request.Id}/approvals")).Status);
    }

    [Fact]
    public async Task A_value_list_a_question_uses_cannot_be_renamed_or_deleted()
    {
        _postgres.SkipIfUnavailable();
        var list = Unique("sites");
        await ReadAsync<JsonObject>(await ConfigAdmin.PostAsync("/api/v1/lists", new { key = list, name = list, items = Sites }), HttpStatusCode.Created);
        var item = await ItemAsync(new { name = "Badge", questions = new object[] { new { key = "site", label = "Site", type = "Choice", listKey = list } } });
        Assert.Equal("Oslo", (await User("Rae").GetJsonAsync<CatalogOfferDto>($"/api/v1/catalog/{item.Key}")).Questions.Single().Options.Single().Label);

        var tag = (await ConfigAdmin.GetAsync($"/api/v1/lists/{list}")).Headers.ETag!.Tag;
        await RefusedAsync(await ConfigAdmin.SendIfMatchAsync(HttpMethod.Post, $"/api/v1/lists/{list}/rename", new { key = Unique("places") }, tag), HttpStatusCode.Conflict, $"catalog item {item.Key}");
        await RefusedAsync(await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, $"/api/v1/lists/{list}", null, tag), HttpStatusCode.Conflict, $"catalog item {item.Key}");
    }

    [Fact]
    public async Task Only_catalog_managers_manage_items_and_hidden_items_cannot_be_requested()
    {
        _postgres.SkipIfUnavailable();
        var item = await ItemAsync(new { name = "Retired phone", isActive = false });
        var requester = User("Rae");
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.GetAsync(Items)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await DeskManager.PostAsync(Items, new { key = Unique("item"), item = new { name = "x" } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await requester.GetAsync($"/api/v1/catalog/{item.Key}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SubmitAsync(requester, item.Key)).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await ConfigAdmin.PostAsync(Items, new { key = item.Key, item = new { name = "Again" } })).StatusCode);
        Assert.Equal((HttpStatusCode)428, (await ConfigAdmin.PutAsync($"{Items}/{item.Key}", new { name = "No tag" })).StatusCode);
        await RefusedAsync(
            await ConfigAdmin.PostAsync(Items, new { key = Unique("item"), item = new { name = "Bad", typeKey = "incident", category = "nope", approvalPolicyKey = "normal_change", questions = new object[] { new { key = "site", label = "Site", type = "Choice", listKey = "nope" } } } }),
            HttpStatusCode.BadRequest, "Choose an active approval policy for service requests");
    }

    [Fact]
    public async Task Reporting_lines_have_no_loops_and_nobody_sets_their_own()
    {
        _postgres.SkipIfUnavailable();
        var (requester, requesterId, _, managerId) = await TeamAsync();
        var rootId = await Root.PersonIdAsync();
        Task<HttpResponseMessage> Set(ApiClient who, Guid person, Guid? manager) => who.PutAsync($"/api/v1/people/{person}/manager", new { managerId = manager });

        Assert.Equal("Max", (string?)(await Root.GetJsonAsync<JsonObject>($"/api/v1/people/{requesterId}"))["manager"]!["displayName"]);
        await RefusedAsync(await Set(Root, managerId, requesterId), HttpStatusCode.BadRequest, "loop");
        await RefusedAsync(await Set(Root, managerId, managerId), HttpStatusCode.BadRequest, "their own manager");
        await RefusedAsync(await Set(Root, managerId, Guid.NewGuid()), HttpStatusCode.BadRequest, "active person");
        Assert.Equal(HttpStatusCode.Forbidden, (await Set(Root, rootId, managerId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Set(Root, requesterId, rootId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Set(requester, requesterId, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Set(DeskManager, requesterId, null)).StatusCode);
        await SetManagerAsync(requesterId, null);
        Assert.Null((await Root.GetJsonAsync<JsonObject>($"/api/v1/people/{requesterId}"))["manager"]);
    }
}
