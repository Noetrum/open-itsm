using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.Audit;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Business rules end to end against real Postgres: rule management with ETags, rules running inside
/// work item saves, and rule-made changes attributed in the audit trail.
/// </summary>
public sealed class RulesTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public RulesTests(PostgresFixture postgres)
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

    private static readonly string[] ImpactOptions = ["low", "high"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient ConfigAdmin => new(_http!, "cfg-admin", "itsm-config-admins");

    private ApiClient Agent => new(_http!, "agent-1", "itsm-agents");

    private ApiClient Alice => new(_http!, "alice");

    private ApiClient Auditor => new(_http!, "auditor-1", "itsm-auditors");

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..30];

    /// <summary>A fresh incident subtype with an impact choice field and a score field.</summary>
    private async Task<string> CreateTypeAsync()
    {
        var type = Unique("ruled");
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync("/api/v1/types", new { key = type, name = "Ruled Incident", parentKey = "incident" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync($"/api/v1/types/{type}/fields", new { key = "impact", label = "Impact", type = "Choice", options = ImpactOptions })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync($"/api/v1/types/{type}/fields", new { key = "score", label = "Score", type = "WholeNumber" })).StatusCode);
        return type;
    }

    private async Task AddRuleAsync(string type, object rule)
    {
        var response = await ConfigAdmin.PostAsync($"/api/v1/types/{type}/rules", rule);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Rules_run_inside_the_save_and_the_audit_trail_names_the_rule()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        await AddRuleAsync(type, new { ruleKey = "default_impact", kind = "Default", fieldKey = "impact", value = "low" });
        await AddRuleAsync(type, new { ruleKey = "score", kind = "Calculated", fieldKey = "score", value = JsonNode.Parse("""{"if": [{"==": [{"var": "ext.impact"}, "high"]}, 10, 1]}""") });
        await AddRuleAsync(type, new { ruleKey = "major", kind = "SetFields", condition = JsonNode.Parse("""{">=": [{"var": "ext.score"}, 10]}"""), assignments = JsonNode.Parse("""{"priority": 1}""") });

        // A self-service user can't set priority 1 themselves in practice, but the rule does it for them.
        var created = await Alice.PostAsync("/api/v1/work-items", new { typeKey = type, title = "Everything is down", priority = 4, ext = new { impact = "high" } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var item = (await created.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        Assert.Equal(1, item.Priority);
        Assert.Equal(10, item.Ext["score"]!.GetValue<int>());

        var defaulted = (await (await Alice.PostAsync("/api/v1/work-items", new { typeKey = type, title = "Minor glitch" })).Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        Assert.Equal("low", defaulted.Ext["impact"]!.GetValue<string>());
        Assert.Equal(1, defaulted.Ext["score"]!.GetValue<int>());

        var audit = await Auditor.GetJsonAsync<AuditPage>($"/api/v1/audit?entityType=servicedesk.work_item&entityId={item.Id}");
        var changes = Assert.Single(audit.Items).Changes.ToDictionary(c => c.Path);
        Assert.Equal("major", changes["priority"].RuleKey);
        Assert.Equal("score", changes["ext.score"].RuleKey);
        Assert.Null(changes["ext.impact"].RuleKey);
        Assert.Null(changes["title"].RuleKey);
    }

    [Fact]
    public async Task Rule_output_that_breaks_validation_is_rejected_and_nothing_is_saved()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        await AddRuleAsync(type, new { ruleKey = "bad_priority", kind = "SetFields", assignments = JsonNode.Parse("""{"priority": 9}""") });

        var response = await Alice.PostAsync("/api/v1/work-items", new { typeKey = type, title = "Should fail" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("(set by rule 'bad_priority')", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rules_are_changed_with_etags_and_only_by_rule_managers()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        var url = $"/api/v1/types/{type}/rules/default_impact";
        await AddRuleAsync(type, new { ruleKey = "default_impact", kind = "Default", fieldKey = "impact", value = "low" });

        var read = await Agent.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var etag = read.Headers.ETag!.Tag;
        var update = new { fieldKey = "impact", value = "high" };

        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.SendIfMatchAsync(HttpMethod.Put, url, update, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await ConfigAdmin.PutAsync(url, update)).StatusCode);

        var updated = await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, url, update, etag);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.NotEqual(etag, updated.Headers.ETag!.Tag);
        Assert.Equal("high", (await updated.Content.ReadFromJsonAsync<RuleDefinitionDto>(ApiClient.Json, Ct))!.Value!.GetValue<string>());

        // The old ETag is now stale for both update and delete.
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, url, update, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, url, null, etag)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, url, null, updated.Headers.ETag!.Tag)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ConfigAdmin.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Dry_run_needs_rule_permission_and_validate_shows_rule_effects_to_anyone()
    {
        _postgres.SkipIfUnavailable();
        var type = await CreateTypeAsync();
        await AddRuleAsync(type, new { ruleKey = "score", kind = "Calculated", fieldKey = "score", value = 7 });
        var record = JsonNode.Parse("""{"priority": 3, "ext": {}}""");
        var draft = new { ruleKey = "score", kind = "Calculated", fieldKey = "score", value = 8 };

        Assert.Equal(HttpStatusCode.Forbidden, (await Alice.GetAsync($"/api/v1/types/{type}/rules")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ConfigAdmin.GetAsync($"/api/v1/types/{type}/rules")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Alice.PostAsync($"/api/v1/types/{type}/rules/dry-run", new { record, draftRule = draft })).StatusCode);

        var dryRun = await ConfigAdmin.PostAsync($"/api/v1/types/{type}/rules/dry-run", new { record, draftRule = draft });
        Assert.Equal(8, (await dryRun.Content.ReadFromJsonAsync<ValidateRecordResponse>(ApiClient.Json, Ct))!.Record["ext"]!["score"]!.GetValue<int>());

        var validate = await Alice.PostAsync($"/api/v1/types/{type}/validate", new { record });
        var result = (await validate.Content.ReadFromJsonAsync<ValidateRecordResponse>(ApiClient.Json, Ct))!;
        Assert.Equal(7, result.Record["ext"]!["score"]!.GetValue<int>());
        Assert.Equal(["score"], result.Form.ReadOnly);
    }
}
