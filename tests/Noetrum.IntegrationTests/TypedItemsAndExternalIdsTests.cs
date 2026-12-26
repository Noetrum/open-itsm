using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Type-scoped work item endpoints, upsert by external id (namespaced per integration) and the live OpenAPI
/// document, against real Postgres.
/// </summary>
public sealed class TypedItemsAndExternalIdsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public TypedItemsAndExternalIdsTests(PostgresFixture postgres)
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

    private static readonly string[] SyncPermissions = ["workitems.create", "workitems.read", "workitems.update"];

    private static readonly string[] Severities = ["sev1", "sev2", "sev3"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient ConfigAdmin => new(_http!, "cfg-admin", "itsm-config-admins");

    private ApiClient Alice => new(_http!, "alice");

    private ApiClient Token(string clientId) => new(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..30];

    private async Task<string> RegisterAsync(params string[] permissions)
    {
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, permissions);
        var network = await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" });
        Assert.Equal(HttpStatusCode.Created, network.StatusCode);
        return clientId;
    }

    private async Task<string> CreateTypeAsync()
    {
        var type = Unique("typed");
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Typed incident", parentKey = "incident" })).StatusCode);
        return type;
    }

    private static async Task<WorkItemDto> ReadAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;

    private static Task<HttpResponseMessage> PutAsync(ApiClient client, string url, object body, string? ifNoneMatch = null) =>
        ifNoneMatch is null ? client.PutAsync(url, body) : client.SendHeadersAsync(HttpMethod.Put, url, body, ("If-None-Match", ifNoneMatch));

    [Fact]
    public async Task Type_scoped_endpoints_only_see_their_type()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var path = $"/api/v1/types/{type}/items";

        var created = await Alice.PostAsync(path, new { title = "Laptop won't boot" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var item = await ReadAsync(created);
        Assert.Equal(type, item.TypeKey);
        Assert.Equal($"{path}/{item.Id}", created.Headers.Location?.ToString());

        Assert.Equal(HttpStatusCode.BadRequest, (await Alice.PostAsync(path, new { typeKey = "task", title = "Mismatch" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Alice.PostAsync("/api/v1/types/no_such_type/items", new { title = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Alice.GetAsync("/api/v1/types/computer/items")).StatusCode);

        var other = await ReadAsync(await Alice.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "Plain incident" }));
        Assert.Equal(HttpStatusCode.NotFound, (await Alice.GetAsync($"{path}/{other.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Root.PatchAsync($"{path}/{other.Id}", """{"title":"Hijack"}""", "\"1\"")).StatusCode);

        var page = await Root.GetJsonAsync<WorkItemPage>(path);
        Assert.Equal(item.Id, Assert.Single(page.Items).Id);

        var read = await Root.GetAsync($"{path}/{item.Id}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var patched = await Root.PatchAsync($"{path}/{item.Id}", """{"title":"Laptop boots now"}""", read.Headers.ETag?.ToString());
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal("Laptop boots now", (await ReadAsync(patched)).Title);
    }

    [Fact]
    public async Task Integrations_upsert_batches_with_a_result_per_entry()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var path = $"/api/v1/types/{type}/items/external";
        var sync = Token(await RegisterAsync(SyncPermissions));

        var first = await sync.PostAsync(path, new
        {
            items = new object[]
            {
                new { externalId = "INC-1", item = new { title = "Printer jam" } },
                new { externalId = "INC-2", item = new { title = "VPN down", priority = 1 } },
                new { externalId = "INC-3", item = new { title = "" } },
            },
        });
        Assert.True(first.StatusCode == HttpStatusCode.OK, await first.Content.ReadAsStringAsync(Ct));
        var results = (await first.Content.ReadFromJsonAsync<BatchUpsertResponse>(ApiClient.Json, Ct))!.Items;
        Assert.Equal([BatchUpsertOutcome.Created, BatchUpsertOutcome.Created, BatchUpsertOutcome.Failed], results.Select(r => r.Outcome));
        Assert.Contains("title", results[2].Errors!.Keys);

        var second = await sync.PostAsync(path, new { items = new object[] { new { externalId = "INC-1", item = new { title = "Printer fixed" } } } });
        var updated = Assert.Single((await second.Content.ReadFromJsonAsync<BatchUpsertResponse>(ApiClient.Json, Ct))!.Items);
        Assert.Equal((BatchUpsertOutcome.Updated, results[0].WorkItemId), (updated.Outcome, updated.WorkItemId));
        Assert.Equal("Printer fixed", (await Root.GetJsonAsync<WorkItemDto>($"/api/v1/work-items/{updated.WorkItemId}")).Title);

        var repeated = new { items = new object[] { new { externalId = "A", item = new { title = "x" } }, new { externalId = "A", item = new { title = "y" } } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await sync.PostAsync(path, repeated)).StatusCode);
        var tooMany = new { items = Enumerable.Range(0, 101).Select(i => new { externalId = $"N-{i}", item = new { title = "x" } }).ToArray() };
        Assert.Equal(HttpStatusCode.BadRequest, (await sync.PostAsync(path, tooMany)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sync.PostAsync("/api/v1/types/no_such_type/items/external", new { items = new object[] { new { externalId = "A", item = new { title = "x" } } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Alice.PostAsync(path, new { items = new object[] { new { externalId = "A", item = new { title = "x" } } } })).StatusCode);
    }

    [Fact]
    public async Task Integrations_upsert_by_their_own_external_ids()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var jira = Token(await RegisterAsync(SyncPermissions));
        var url = $"/api/v1/types/{type}/items/external/JIRA-1";

        var created = await jira.PutAsync(url, new { title = "From Jira", priority = 2 });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var item = await ReadAsync(created);

        // The sync tool sends the whole record again; create-only fields may repeat but not change.
        var updated = await jira.PutAsync(url, new { typeKey = type, title = "From Jira, edited", priority = 2, requesterId = item.Requester.Id });
        Assert.True(updated.StatusCode == HttpStatusCode.OK, await updated.Content.ReadAsStringAsync(Ct));
        var updatedItem = await ReadAsync(updated);
        Assert.Equal(item.Id, updatedItem.Id);
        Assert.Equal("From Jira, edited", updatedItem.Title);

        Assert.Equal(HttpStatusCode.BadRequest, (await jira.PutAsync(url, new { title = "x", requesterId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await PutAsync(jira, url, new { title = "x" }, ifNoneMatch: "*")).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await jira.SendIfMatchAsync(HttpMethod.Put, url, new { title = "x" }, "\"1\"")).StatusCode);

        var current = await jira.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        Assert.Equal(item.Id, (await ReadAsync(current)).Id);
        var matched = await jira.SendIfMatchAsync(HttpMethod.Put, url, new { title = "Matched" }, current.Headers.ETag?.ToString() ?? string.Empty);
        Assert.Equal(HttpStatusCode.OK, matched.StatusCode);

        // Another integration's JIRA-1 is a different item: ids are namespaced per client.
        var other = Token(await RegisterAsync(SyncPermissions));
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(url)).StatusCode);
        var theirs = await other.PutAsync(url, new { title = "Other system" });
        Assert.Equal(HttpStatusCode.Created, theirs.StatusCode);
        Assert.NotEqual(item.Id, (await ReadAsync(theirs)).Id);

        // The same id under another type is a conflict, not a second item.
        var wrongType = await jira.PutAsync("/api/v1/types/incident/items/external/JIRA-1", new { title = "x" });
        Assert.Equal(HttpStatusCode.Conflict, wrongType.StatusCode);

        var refs = await Root.GetJsonAsync<List<ExternalRefDto>>($"/api/v1/work-items/{item.Id}/external-refs");
        Assert.Equal("JIRA-1", Assert.Single(refs).ExternalId);
    }

    [Fact]
    public async Task People_cant_use_external_ids_and_ids_are_validated()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await Root.PutAsync($"/api/v1/types/{type}/items/external/X-1", new { title = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Root.GetAsync($"/api/v1/types/{type}/items/external/X-1")).StatusCode);

        var jira = Token(await RegisterAsync(SyncPermissions));
        Assert.Equal(HttpStatusCode.BadRequest, (await jira.PutAsync($"/api/v1/types/{type}/items/external/%20padded", new { title = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await jira.PutAsync($"/api/v1/types/{type}/items/external/{new string('x', 201)}", new { title = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await jira.PutAsync("/api/v1/types/no_such_type/items/external/X-1", new { title = "x" })).StatusCode);

        // Validation still applies on create.
        Assert.Equal(HttpStatusCode.BadRequest, (await jira.PutAsync($"/api/v1/types/{type}/items/external/X-2", new { title = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await jira.GetAsync($"/api/v1/types/{type}/items/external/X-2")).StatusCode);

        // Without workitems.update an integration can create but not overwrite.
        var createOnly = Token(await RegisterAsync("workitems.create", "workitems.read"));
        Assert.Equal(HttpStatusCode.Created, (await createOnly.PutAsync($"/api/v1/types/{type}/items/external/X-3", new { title = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await createOnly.PutAsync($"/api/v1/types/{type}/items/external/X-3", new { title = "y" })).StatusCode);
    }

    [Fact]
    public async Task Concurrent_upserts_of_one_id_create_one_item()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var jira = Token(await RegisterAsync(SyncPermissions));
        var url = $"/api/v1/types/{type}/items/external/RACE-1";

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => jira.PutAsync(url, new { title = $"Attempt {i}" })));

        // Each request either created it, updated it, or lost an update race (412) and can retry.
        var statuses = string.Join(", ", responses.Select(r => (int)r.StatusCode));
        Assert.True(responses.All(r => r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK or HttpStatusCode.PreconditionFailed), statuses);
        Assert.True(responses.Count(r => r.StatusCode == HttpStatusCode.Created) == 1, statuses);
        var ids = new HashSet<Guid>();
        foreach (var response in responses.Where(r => r.IsSuccessStatusCode))
        {
            ids.Add((await ReadAsync(response)).Id);
        }

        Assert.Single(ids);
        Assert.Single((await Root.GetJsonAsync<WorkItemPage>($"/api/v1/types/{type}/items")).Items);
    }

    [Fact]
    public async Task The_live_document_describes_each_types_fields()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync($"/api/v1/types/{type}/fields", new { key = "severity", label = "Severity", type = "Choice", options = Severities, isRequired = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync($"/api/v1/types/{type}/fields", new { key = "detected_at", label = "Detected at", type = "DateTime" })).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _http!.GetAsync("/api/v1/openapi/types.json", Ct)).StatusCode);

        var doc = await Alice.GetJsonAsync<JsonObject>("/api/v1/openapi/types.json");
        Assert.Equal("3.1.1", doc["openapi"]!.GetValue<string>());
        var name = TypeApiDocument.SchemaName(type);
        var ext = doc["components"]!["schemas"]![$"{name}Ext"]!;
        Assert.Equal(Severities, ext["properties"]!["severity"]!["enum"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.Equal("date-time", ext["properties"]!["detected_at"]!["format"]!.GetValue<string>());
        Assert.False(ext["additionalProperties"]!.GetValue<bool>());
        Assert.NotNull(doc["paths"]![$"/api/v1/types/{type}/items"]!["post"]);
        Assert.NotNull(doc["paths"]![$"/api/v1/types/{type}/items/external/{{externalId}}"]!["put"]);

        // Abstract types have no endpoints.
        Assert.Null(doc["paths"]!["/api/v1/types/work_item/items"]);

        var status = doc["components"]!["schemas"]![$"{name}Patch"]!["properties"]!["status"]!["enum"]!.AsArray();
        Assert.Contains(status, s => s!.GetValue<string>() == "new");
    }
}
