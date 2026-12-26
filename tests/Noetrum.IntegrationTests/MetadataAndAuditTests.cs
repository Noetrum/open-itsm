using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.Audit;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Testing;
using Npgsql;

namespace Noetrum.IntegrationTests;

/// <summary>End-to-end against real Postgres: migrations, metadata API, role enforcement and the audit trail.</summary>
public sealed class MetadataAndAuditTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public MetadataAndAuditTests(PostgresFixture postgres)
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

    private static readonly string[] SeverityOptions = ["sev1", "sev2"];

    private ApiClient ConfigAdmin => new(_http!, "cfg-admin", "itsm-config-admins");

    private ApiClient Auditor => new(_http!, "auditor-1", "itsm-auditors");

    private ApiClient Requester => new(_http!, "alice");

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..30];

    [Fact]
    public async Task Migrations_create_module_schemas_and_tables()
    {
        _postgres.SkipIfUnavailable();

        await using var connection = new NpgsqlConnection(_postgres.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            "select table_schema || '.' || table_name from information_schema.tables where table_schema in ('audit', 'metadata') and table_name not like '\\_\\_%' order by 1",
            connection);
        var tables = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            tables.Add(reader.GetString(0));
        }

        Assert.Equal(["audit.entries", "metadata.fields", "metadata.lifecycles", "metadata.rules", "metadata.types", "metadata.value_list_items", "metadata.value_lists"], tables);
    }

    [Fact]
    public async Task Admin_defines_derived_type_with_inherited_fields_and_rules_and_users_can_validate()
    {
        _postgres.SkipIfUnavailable();
        var type = Unique("sec_inc");
        var severity = Unique("severity");

        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Security Incident", parentKey = "incident" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types/incident/fields", new { key = severity, label = "Severity", type = "Choice", options = SeverityOptions })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync($"/api/v1/types/{type}/fields", new
        {
            key = "breach_reported",
            label = "Breach reported",
            type = "Boolean",
            requiredWhen = JsonNode.Parse($$"""{"==": [{"var": "ext.{{severity}}"}, "sev1"]}"""),
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync($"/api/v1/types/{type}/rules", new
        {
            ruleKey = "sev1_is_p1",
            condition = JsonNode.Parse($$"""{"or": [{"!=": [{"var": "ext.{{severity}}"}, "sev1"]}, {"==": [{"var": "priority"}, 1]}]}"""),
            message = "Sev1 security incidents must be P1",
        })).StatusCode);

        // Any signed-in user can read the schema (forms need it)...
        var resolved = await Requester.GetJsonAsync<ResolvedTypeDto>($"/api/v1/types/{type}");
        Assert.Equal(["work_item", "incident", type], resolved.Lineage);
        Assert.Contains(resolved.Fields, f => f.Key == severity && f.DeclaredOn == "incident");
        Assert.Contains(resolved.Fields, f => f.Key == "breach_reported" && f.DeclaredOn == type);

        // ...and dry-run validation reports required-when and rule failures.
        var response = await Requester.PostAsync($"/api/v1/types/{type}/validate", new
        {
            record = JsonNode.Parse($$$"""{"priority": 3, "ext": {"{{{severity}}}": "sev1"}}"""),
        });
        var validation = await response.Content.ReadFromJsonAsync<ValidateRecordResponse>(ApiClient.Json, TestContext.Current.CancellationToken);
        Assert.False(validation!.IsValid);
        Assert.Contains(validation.Errors, e => e.Path == "ext.breach_reported" && e.Code == "required");
        Assert.Contains(validation.Errors, e => e.RuleKey == "sev1_is_p1");
    }

    [Theory]
    [InlineData("alice", null)]
    [InlineData("agent-1", "itsm-agents")]
    [InlineData("manager-1", "itsm-desk-managers")]
    [InlineData("auditor-1", "itsm-auditors")]
    public async Task Only_configuration_admins_can_change_metadata(string subject, string? groups)
    {
        _postgres.SkipIfUnavailable();
        var client = new ApiClient(_http!, subject, groups);

        var response = await client.PostAsync("/api/v1/types", new { key = Unique("nope"), name = "Nope", parentKey = "incident" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Duplicate_type_is_a_conflict()
    {
        _postgres.SkipIfUnavailable();
        var key = Unique("dup");

        await ConfigAdmin.PostAsync("/api/v1/types", new { key, name = "Dup", parentKey = "task" });
        var second = await ConfigAdmin.PostAsync("/api/v1/types", new { key, name = "Dup", parentKey = "task" });

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Metadata_changes_are_audited_with_the_acting_user_and_readable_only_by_auditors()
    {
        _postgres.SkipIfUnavailable();
        var actor = new ApiClient(_http!, $"cfg-{Guid.NewGuid():N}", "itsm-config-admins");
        var key = Unique("audited");

        await actor.PostAsync("/api/v1/types", new { key, name = "Audited Type", parentKey = "task" });

        var actorId = await ActorIdOf(actor);
        var page = await Auditor.GetJsonAsync<AuditPage>($"/api/v1/audit?entityType=metadata.type&actorId={actorId}");
        var entry = Assert.Single(page.Items);
        Assert.Equal("Created", entry.Action.ToString());
        Assert.Equal("User", entry.ActorKind.ToString());
        Assert.Contains(entry.Changes, c => c.Path == "key" && c.New!.GetValue<string>() == key);
        Assert.Contains(entry.Changes, c => c.Path == "family" && c.New!.GetValue<string>() == "WorkItem");

        Assert.Equal(HttpStatusCode.Forbidden, (await actor.GetAsync("/api/v1/audit")).StatusCode);
    }

    [Fact]
    public async Task Audit_log_filters_by_time_in_any_offset()
    {
        _postgres.SkipIfUnavailable();
        var actor = new ApiClient(_http!, $"cfg-{Guid.NewGuid():N}", "itsm-config-admins");
        await actor.PostAsync("/api/v1/types", new { key = Unique("timed"), name = "Timed", parentKey = "task" });
        var actorId = await ActorIdOf(actor);
        var at = (await Auditor.GetJsonAsync<AuditPage>($"/api/v1/audit?entityType=metadata.type&actorId={actorId}")).Items.Single().OccurredAt;

        // Times in another offset name the same instants.
        static string Q(DateTimeOffset t) => Uri.EscapeDataString(t.ToOffset(TimeSpan.FromHours(1)).ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        async Task<int> CountAsync(string range) =>
            (await Auditor.GetJsonAsync<AuditPage>($"/api/v1/audit?entityType=metadata.type&actorId={actorId}&{range}")).Items.Count;

        var tick = TimeSpan.FromMilliseconds(1);
        Assert.Equal(1, await CountAsync($"from={Q(at)}"));
        Assert.Equal(0, await CountAsync($"from={Q(at + tick)}"));
        Assert.Equal(0, await CountAsync($"to={Q(at)}"));
        Assert.Equal(1, await CountAsync($"from={Q(at - tick)}&to={Q(at + tick)}"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Auditor.GetAsync($"/api/v1/audit?from={Q(at)}&to={Q(at)}")).StatusCode);
    }

    [Fact]
    public async Task Audit_log_pages_newest_first_with_keyset_cursor()
    {
        _postgres.SkipIfUnavailable();
        var actor = new ApiClient(_http!, $"cfg-{Guid.NewGuid():N}", "itsm-config-admins");
        var keys = new[] { Unique("p1"), Unique("p2"), Unique("p3") };
        foreach (var key in keys)
        {
            await actor.PostAsync("/api/v1/types", new { key, name = key, parentKey = "task" });
        }

        // Signing in also audits the person record being created, so look at type changes only.
        var actorId = await ActorIdOf(actor);
        var first = await Auditor.GetJsonAsync<AuditPage>($"/api/v1/audit?entityType=metadata.type&actorId={actorId}&limit=2");
        var second = await Auditor.GetJsonAsync<AuditPage>($"/api/v1/audit?entityType=metadata.type&actorId={actorId}&limit=2&before={first.NextBefore}");

        Assert.Equal(2, first.Items.Count);
        Assert.NotNull(first.NextBefore);
        Assert.Single(second.Items);
        Assert.Null(second.NextBefore);
        var order = first.Items.Concat(second.Items).Select(e => e.Changes.Single(c => c.Path == "key").New!.GetValue<string>());
        Assert.Equal(keys.Reverse(), order);
    }

    private static async Task<string> ActorIdOf(ApiClient client) =>
        (await client.GetJsonAsync<Noetrum.Modules.Access.MeResponse>("/api/v1/me")).Subject!;
}
