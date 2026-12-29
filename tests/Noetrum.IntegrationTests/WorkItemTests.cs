using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.SharedKernel.Domain;
using Noetrum.Testing;
using Npgsql;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Work items end to end against real Postgres: derived types, row-level scopes driven by directory
/// group membership (synced from IdP group claims), ETags and the audit trail.
/// </summary>
public sealed partial class WorkItemTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";

    private static readonly string[] AttackVectors = ["email", "web", "usb"];

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public WorkItemTests(PostgresFixture postgres)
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

    private ApiClient Alice => new(_http!, "alice", claims: "name=Alice Example");

    private ApiClient Bob => new(_http!, "bob");

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private ApiClient ConfigAdmin => new(_http!, "cfg-admin", "itsm-config-admins");

    private ApiClient Auditor => new(_http!, "auditor-1", "itsm-auditors");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    /// <summary>An agent whose token carries the IdP group linked to <paramref name="group"/>.</summary>
    private ApiClient Agent(string subject, TestGroup group) => new(_http!, subject, $"itsm-agents,{group.ExternalId}");

    private sealed record TestGroup(Guid Id, string ExternalId);

    [GeneratedRegex("^INC[0-9]{6,}$")]
    private static partial Regex IncidentNumber();

    private async Task<TestGroup> CreateLinkedGroupAsync(string prefix)
    {
        var key = $"{prefix}-{Guid.NewGuid():N}"[..20];
        var response = await Root.PostAsync("/api/v1/groups", new { key, name = prefix, externalId = $"idp-{key}" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<Guid>();
        return new TestGroup(id, $"idp-{key}");
    }

    private static async Task<(WorkItemDto Item, string ETag)> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        var item = await response.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct);
        return (item!, response.Headers.ETag!.Tag);
    }

    private async Task<(WorkItemDto Item, string ETag)> CreateRoutedIncidentAsync(TestGroup group) =>
        await ReadAsync(
            await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "Switch down", requesterId = await Alice.PersonIdAsync(), assignmentGroupId = group.Id }),
            HttpStatusCode.Created);

    [Fact]
    public async Task Text_that_cannot_be_used_is_a_bad_request()
    {
        _postgres.SkipIfUnavailable();

        var inTitle = await Alice.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "a\0b" });
        var inQuery = await Auditor.GetAsync("/api/v1/audit?entityType=%00");
        var (item, etag) = await ReadAsync(await Alice.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "Fine" }), HttpStatusCode.Created);
        var halfPair = await DeskManager.PatchAsync($"/api/v1/work-items/{item.Id}", """{"title":"\ud800"}""", etag);

        Assert.Equal(HttpStatusCode.BadRequest, inTitle.StatusCode);
        Assert.Equal("application/problem+json", inTitle.Content.Headers.ContentType?.MediaType);
        Assert.Contains("NUL", await inTitle.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, inQuery.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, halfPair.StatusCode);
    }

    [Fact]
    public async Task Migration_creates_work_items_table_and_number_sequence()
    {
        _postgres.SkipIfUnavailable();
        await _http!.GetAsync("/health", Ct);

        await using var connection = new NpgsqlConnection(_postgres.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            "select (select count(*) from information_schema.tables where table_schema = 'servicedesk' and table_name = 'work_items')"
            + " + (select count(*) from information_schema.sequences where sequence_schema = 'servicedesk' and sequence_name = 'work_item_number_seq')",
            connection);

        Assert.Equal(2L, await command.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task Requester_creates_and_reads_their_own_incident_and_others_cannot_see_it()
    {
        _postgres.SkipIfUnavailable();

        var response = await Alice.PostAsync(WorkItems, new { typeKey = "incident", title = "Laptop won't boot", priority = 2 });
        var (item, etag) = await ReadAsync(response, HttpStatusCode.Created);

        Assert.Equal($"/api/v1/work-items/{item.Id}", response.Headers.Location?.OriginalString);
        Assert.Matches(IncidentNumber(), item.Number);
        Assert.Equal(new PersonRefDto(await Alice.PersonIdAsync(), "Alice Example"), item.Requester);
        Assert.Equal(StateCategory.New, item.StateCategory);
        Assert.Matches("^\"[0-9]+\"$", etag);

        var (reread, rereadTag) = await ReadAsync(await Alice.GetAsync($"{WorkItems}/{item.Id}"), HttpStatusCode.OK);
        Assert.Equal(item.Number, reread.Number);
        Assert.Equal(etag, rereadTag);

        Assert.Equal(HttpStatusCode.NotFound, (await Bob.GetAsync($"{WorkItems}/{item.Id}")).StatusCode);
        Assert.DoesNotContain((await Bob.GetJsonAsync<WorkItemPage>(WorkItems)).Items, i => i.Id == item.Id);
        Assert.Contains((await Alice.GetJsonAsync<WorkItemPage>(WorkItems)).Items, i => i.Id == item.Id);
    }

    [Fact]
    public async Task Requester_cannot_edit_route_or_file_for_others()
    {
        _postgres.SkipIfUnavailable();
        var network = await CreateLinkedGroupAsync("network");
        var (item, etag) = await ReadAsync(await Alice.PostAsync(WorkItems, new { typeKey = "incident", title = "Mouse broken" }), HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.Forbidden, (await Alice.PatchAsync($"{WorkItems}/{item.Id}", """{"priority":1}""", etag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Alice.PostAsync(WorkItems, new { typeKey = "incident", title = "x", assignmentGroupId = network.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Alice.PostAsync(WorkItems, new { typeKey = "incident", title = "x", requesterId = await Bob.PersonIdAsync() })).StatusCode);
    }

    [Fact]
    public async Task Agents_see_and_work_only_their_groups_items()
    {
        _postgres.SkipIfUnavailable();
        var network = await CreateLinkedGroupAsync("network");
        var database = await CreateLinkedGroupAsync("database");
        var nina = Agent("nina", network);
        var dave = Agent("dave", database);
        var ninaId = await nina.PersonIdAsync();
        var (item, etag) = await CreateRoutedIncidentAsync(network);
        var url = $"{WorkItems}/{item.Id}";

        Assert.Contains((await nina.GetJsonAsync<WorkItemPage>($"{WorkItems}?coreType=incident")).Items, i => i.Id == item.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await dave.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await dave.PatchAsync(url, """{"priority":1}""", etag)).StatusCode);

        var (taken, newTag) = await ReadAsync(
            await nina.PatchAsync(url, $$"""{"assigneeId":"{{ninaId}}","status":"in_progress"}""", etag), HttpStatusCode.OK);
        Assert.Equal(ninaId, taken.Assignee?.Id);
        Assert.Equal(network.Id, taken.AssignmentGroup?.Id);
        Assert.Equal(StateCategory.Active, taken.StateCategory);
        Assert.NotEqual(etag, newTag);

        Assert.Equal(HttpStatusCode.Forbidden, (await nina.PatchAsync(url, $$"""{"assignmentGroupId":"{{database.Id}}"}""", newTag)).StatusCode);
    }

    [Fact]
    public async Task Losing_the_idp_group_revokes_group_access()
    {
        _postgres.SkipIfUnavailable();
        var network = await CreateLinkedGroupAsync("network");
        var (item, _) = await CreateRoutedIncidentAsync(network);
        var url = $"{WorkItems}/{item.Id}";

        Assert.Equal(HttpStatusCode.OK, (await Agent("olga", network).GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await new ApiClient(_http!, "olga", "itsm-agents").GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Assignee_must_belong_to_the_assignment_group()
    {
        _postgres.SkipIfUnavailable();
        var network = await CreateLinkedGroupAsync("network");
        var outsider = await Bob.PersonIdAsync();
        var member = await Agent("nick", network).PersonIdAsync();

        var rejected = await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "x", assignmentGroupId = network.Id, assigneeId = outsider });
        var accepted = await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title = "x", assignmentGroupId = network.Id, assigneeId = member });

        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.NotNull((await rejected.Content.ReadFromJsonAsync<JsonObject>(Ct))!["errors"]!["assigneeId"]);
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
    }

    [Fact]
    public async Task Updates_require_a_current_etag()
    {
        _postgres.SkipIfUnavailable();
        var (item, etag) = await CreateRoutedIncidentAsync(await CreateLinkedGroupAsync("network"));
        var url = $"{WorkItems}/{item.Id}";

        Assert.Equal(HttpStatusCode.PreconditionRequired, (await DeskManager.PatchAsync(url, """{"priority":1}""", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync(url, """{"priority":1}""", etag)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await DeskManager.PatchAsync(url, """{"priority":2}""", etag)).StatusCode);
    }

    [Fact]
    public async Task Invalid_patches_return_validation_problems()
    {
        _postgres.SkipIfUnavailable();
        var (item, etag) = await CreateRoutedIncidentAsync(await CreateLinkedGroupAsync("network"));
        var url = $"{WorkItems}/{item.Id}";
        var (_, activeTag) = await ReadAsync(await DeskManager.PatchAsync(url, """{"status":"in_progress"}""", etag), HttpStatusCode.OK);

        var transition = await DeskManager.PatchAsync(url, """{"status":"new"}""", activeTag);
        var readOnly = await DeskManager.PatchAsync(url, $$"""{"requesterId":"{{Guid.NewGuid()}}"}""", activeTag);

        Assert.Equal(HttpStatusCode.BadRequest, transition.StatusCode);
        Assert.NotNull((await transition.Content.ReadFromJsonAsync<JsonObject>(Ct))!["errors"]!["status"]);
        Assert.Equal(HttpStatusCode.BadRequest, readOnly.StatusCode);
        Assert.NotNull((await readOnly.Content.ReadFromJsonAsync<JsonObject>(Ct))!["errors"]!["requesterId"]);
    }

    [Fact]
    public async Task Filter_translates_to_sql_including_enums_ids_and_dates()
    {
        _postgres.SkipIfUnavailable();
        var network = await CreateLinkedGroupAsync("network");
        var (item, etag) = await CreateRoutedIncidentAsync(network);
        await DeskManager.PatchAsync($"{WorkItems}/{item.Id}", """{"status":"in_progress","priority":1}""", etag);
        await CreateRoutedIncidentAsync(network);

        var filter = $$"""{"and":[{"==":[{"var":"stateCategory"},"Active"]},{"==":[{"var":"assignmentGroupId"},"{{network.Id}}"]},{">=":[{"var":"createdAt"},"2000-01-01T00:00:00Z"]},{"in":["Switch",{"var":"title"}]}]}""";
        var page = await DeskManager.GetJsonAsync<WorkItemPage>($"{WorkItems}?filter={Uri.EscapeDataString(filter)}");

        Assert.Equal([item.Id], page.Items.Select(i => i.Id));
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.GetAsync($"{WorkItems}?filter={Uri.EscapeDataString("""{"var":"nope"}""")}")).StatusCode);
    }

    [Fact]
    public async Task Abstract_and_non_work_item_types_are_rejected()
    {
        _postgres.SkipIfUnavailable();

        Assert.Equal(HttpStatusCode.BadRequest, (await Alice.PostAsync(WorkItems, new { typeKey = "work_item", title = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Alice.PostAsync(WorkItems, new { typeKey = "server", title = "x" })).StatusCode);
    }

    [Fact]
    public async Task Derived_type_custom_fields_are_validated_stored_and_audited()
    {
        _postgres.SkipIfUnavailable();
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types", new { key = "security_incident", name = "Security Incident", parentKey = "incident" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types/security_incident/fields",
            new { key = "attack_vector", label = "Attack vector", type = "Choice", options = AttackVectors, isRequired = true })).StatusCode);

        var missing = await Alice.PostAsync(WorkItems, new { typeKey = "security_incident", title = "Phishing email" });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.NotNull((await missing.Content.ReadFromJsonAsync<JsonObject>(Ct))!["errors"]!["ext.attack_vector"]);

        var (item, etag) = await ReadAsync(
            await DeskManager.PostAsync(WorkItems, new { typeKey = "security_incident", title = "Phishing email", requesterId = await Alice.PersonIdAsync(), ext = new { attack_vector = "email" } }),
            HttpStatusCode.Created);
        Assert.Equal("incident", item.CoreTypeKey);
        Assert.Matches(IncidentNumber(), item.Number);

        var invalid = await DeskManager.PatchAsync($"{WorkItems}/{item.Id}", """{"ext":{"attack_vector":"carrier pigeon"}}""", etag);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PatchAsync($"{WorkItems}/{item.Id}", """{"ext":{"attack_vector":"web"},"priority":1}""", etag)).StatusCode);

        var audit = await Auditor.GetJsonAsync<JsonObject>($"/api/v1/audit?entityType=servicedesk.work_item&entityId={item.Id}");
        var entries = audit["items"]!.AsArray();
        Assert.Equal(["Updated", "Created"], entries.Select(e => e!["action"]!.GetValue<string>()));
        var changes = entries[0]!["changes"]!.AsArray().Select(c => c!["path"]!.GetValue<string>()).Order(StringComparer.Ordinal);
        Assert.Equal(["ext.attack_vector", "priority"], changes);
        Assert.Equal("mia", entries[0]!["actorId"]!.GetValue<string>());
    }
}
