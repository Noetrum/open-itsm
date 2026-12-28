using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// The sections of a configuration package that other modules own: SLAs, approval policies, the catalog, commands and
/// automation. See <see cref="MetadataPackageTests"/> for types and lists.
/// </summary>
public sealed class ConfigurationPackageTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Package = "/api/v1/metadata/package";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public ConfigurationPackageTests(PostgresFixture postgres)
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

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..20];

    private static async Task<JsonObject> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {body}");
        return JsonNode.Parse(body)!.AsObject();
    }

    private static async Task<MetadataImportResult> ImportAsync(
        ApiClient client, JsonNode package, string query = "", HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await client.PostAsync($"{Package}/import{query}", package);
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<MetadataImportResult>(ApiClient.Json, Ct))!;
    }

    private async Task<(Guid Id, string Key)> CreateGroupAsync()
    {
        var key = Unique("team");
        var group = await ReadAsync(await Root.PostAsync("/api/v1/groups", new { key, name = key }), HttpStatusCode.Created);
        return (group["id"]!.GetValue<Guid>(), key);
    }

    /// <summary>Someone who has signed in, with an email address the identity provider did or didn't verify.</summary>
    private async Task<(Guid Id, string Email)> CreatePersonAsync(bool verified = true)
    {
        var subject = Unique("person");
        var email = $"{subject}@example.test";
        var person = new ApiClient(_http!, subject, claims: $"name={subject};email={email};email_verified={(verified ? "true" : "false")}");
        return (await person.PersonIdAsync(), email);
    }

    private sealed record Keys(string Type, string Calendar, string Sla, string Policy, string Item, string Command, string Rule);

    /// <summary>One entry in every section, each depending on another that only the package has.</summary>
    private static (JsonObject Package, Keys Keys) FullPackage(string group, string person)
    {
        var keys = new Keys(Unique("type"), Unique("cal"), Unique("sla"), Unique("appr"), Unique("item"), Unique("cmd"), Unique("rule"));
        var package = JsonNode.Parse($$"""
            {
              "formatVersion": 1,
              "types": [{ "key": "{{keys.Type}}", "name": "Packaged request", "parentKey": "service_request",
                "rules": [{ "ruleKey": "route", "kind": "SetFields", "condition": { "==": [{ "var": "priority" }, 1] }, "assignments": { "assignmentGroupId": "@group:{{group}}" } }] }],
              "slaCalendars": [{ "key": "{{keys.Calendar}}", "name": "Round the clock", "timeZone": "UTC", "alwaysOpen": true }],
              "slaPolicies": [{ "key": "{{keys.Sla}}", "name": "Packaged", "typeKey": "{{keys.Type}}", "calendarKey": "{{keys.Calendar}}", "resolutionMinutes": 60, "order": 900,
                "condition": { "in": [{ "var": "assignmentGroupId" }, ["@group:{{group}}"]] } }],
              "approvalPolicies": [{ "key": "{{keys.Policy}}", "name": "Packaged", "coreTypeKey": "service_request",
                "stages": [{ "key": "boss", "name": "Boss", "source": "Person", "person": "{{person}}" }] }],
              "catalogItems": [{ "key": "{{keys.Item}}", "name": "Packaged item", "typeKey": "{{keys.Type}}", "assignmentGroup": "{{group}}", "approvalPolicyKey": "{{keys.Policy}}",
                "questions": [{ "key": "size", "label": "Size", "type": "Choice", "options": ["S", "L"] }],
                "tasks": [{ "title": "Order it", "assignmentGroup": "{{group}}" }, { "title": "Hand it over" }] }],
              "commands": [{ "key": "{{keys.Command}}", "typeKey": "{{keys.Type}}", "name": "Hand to the team", "patch": { "assignmentGroupId": "@group:{{group}}", "assigneeId": null } }],
              "cmdbCommands": [{ "key": "{{keys.Command}}", "typeKey": "server", "name": "Hand to the team", "patch": { "ownerGroupId": "@group:{{group}}", "ext": { "location": null } } }],
              "automationRules": [{ "key": "{{keys.Rule}}", "name": "Packaged", "typeKey": "{{keys.Type}}", "triggers": ["workitem.created"], "isEnabled": false,
                "condition": { "==": [{ "var": "requesterId" }, "@person:{{person}}"] },
                "actions": [{ "kind": "Assign", "assignmentGroup": "{{group}}", "assignee": "{{person}}" }] }]
            }
            """)!.AsObject();
        return (package, keys);
    }

    [Fact]
    public async Task Every_section_imports_together_and_exports_with_names_instead_of_ids()
    {
        _postgres.SkipIfUnavailable();
        var (groupId, group) = await CreateGroupAsync();
        var (personId, email) = await CreatePersonAsync();
        var (package, keys) = FullPackage(group, email);

        // A dry run checks entries against others that only the package has, and leaves nothing behind.
        var dry = await ImportAsync(Root, package, "?dryRun=true");
        Assert.False(dry.Applied);
        Assert.All(dry.Items, i => Assert.True(i.Outcome == PackageOutcome.Created, $"{i.Kind} {i.Key}: {string.Join(' ', i.Messages)}"));
        Assert.Equal(
            ["approvalPolicy", "automationRule", "catalogItem", "cmdbCommand", "command", "rule", "slaCalendar", "slaPolicy", "type"],
            dry.Items.Select(i => i.Kind).Order(StringComparer.Ordinal));
        Assert.Equal(HttpStatusCode.NotFound, (await Root.GetAsync($"/api/v1/types/{keys.Type}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Root.GetAsync($"/api/v1/sla/calendars/{keys.Calendar}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Root.GetAsync($"/api/v1/automation/rules/{keys.Rule}")).StatusCode);

        Assert.True((await ImportAsync(Root, package)).Applied);
        var rule = await Root.GetJsonAsync<JsonObject>($"/api/v1/automation/rules/{keys.Rule}");
        Assert.Equal(groupId, rule["actions"]![0]!["assignmentGroupId"]!.GetValue<Guid>());
        Assert.Equal(personId, rule["actions"]![0]!["assigneeId"]!.GetValue<Guid>());
        Assert.Equal(personId.ToString(), rule["condition"]!["=="]![1]!.GetValue<string>());
        var policy = await Root.GetJsonAsync<JsonObject>($"/api/v1/approval-policies/{keys.Policy}");
        Assert.Equal(personId, policy["stages"]![0]!["personId"]!.GetValue<Guid>());
        var item = await Root.GetJsonAsync<JsonObject>($"/api/v1/catalog-items/{keys.Item}");
        Assert.Equal(keys.Policy, item["approvalPolicyKey"]!.GetValue<string>());
        Assert.Equal(groupId, item["tasks"]![0]!["assignmentGroupId"]!.GetValue<Guid>());
        var packagedRule = await Root.GetJsonAsync<JsonObject>($"/api/v1/types/{keys.Type}/rules/route");
        Assert.Equal(groupId.ToString(), packagedRule["assignments"]!["assignmentGroupId"]!.GetValue<string>());

        // A null in a command's patch clears the field, so it has to survive.
        var command = await Root.GetJsonAsync<JsonObject>($"/api/v1/commands/{keys.Command}");
        Assert.Equal(groupId.ToString(), command["patch"]!["assignmentGroupId"]!.GetValue<string>());
        Assert.True(command["patch"]!.AsObject().ContainsKey("assigneeId"));

        var ciCommand = await Root.GetJsonAsync<JsonObject>($"/api/v1/cmdb/commands/{keys.Command}");
        Assert.Equal(groupId.ToString(), ciCommand["patch"]!["ownerGroupId"]!.GetValue<string>());
        Assert.True(ciCommand["patch"]!["ext"]!.AsObject().ContainsKey("location"));

        // The export names them again, and importing it here changes nothing.
        var exported = await Root.GetJsonAsync<JsonObject>(Package);
        JsonNode Entry(string section, string key) => exported[section]!.AsArray().Single(e => (string?)e!["key"] == key)!;
        Assert.Equal(email, (string?)Entry("approvalPolicies", keys.Policy)["stages"]![0]!["person"]);
        Assert.Equal(group, (string?)Entry("catalogItems", keys.Item)["assignmentGroup"]);
        Assert.Equal(group, (string?)Entry("catalogItems", keys.Item)["tasks"]![0]!["assignmentGroup"]);
        Assert.Equal($"@group:{group}", (string?)Entry("slaPolicies", keys.Sla)["condition"]!["in"]![1]![0]);
        Assert.Equal($"@group:{group}", (string?)Entry("commands", keys.Command)["patch"]!["assignmentGroupId"]);
        Assert.Equal($"@group:{group}", (string?)Entry("cmdbCommands", keys.Command)["patch"]!["ownerGroupId"]);
        Assert.Equal($"@person:{email}", (string?)Entry("automationRules", keys.Rule)["condition"]!["=="]![1]);
        Assert.Equal(email, (string?)Entry("automationRules", keys.Rule)["actions"]![0]!["assignee"]);
        Assert.Equal($"@group:{group}", (string?)Entry("types", keys.Type)["rules"]![0]!["assignments"]!["assignmentGroupId"]);
        // A package that says nothing about a command's roles leaves a restriction made here alone.
        var commandUrl = $"/api/v1/commands/{keys.Command}";
        var limited = new { typeKey = keys.Type, name = "Hand to the team", patch = command["patch"], roles = new[] { "team_lead" } };
        Assert.Equal(HttpStatusCode.OK, (await Root.SendIfMatchAsync(HttpMethod.Put, commandUrl, limited, (await Root.GetAsync(commandUrl)).Headers.ETag!.ToString())).StatusCode);
        exported = await Root.GetJsonAsync<JsonObject>(Package);
        Assert.Equal("team_lead", (string?)Entry("commands", keys.Command)["roles"]![0]);
        foreach (var source in new[] { exported, package })
        {
            var again = await ImportAsync(Root, source);
            Assert.All(again.Items, i => Assert.True(i.Outcome == PackageOutcome.Unchanged, $"{i.Kind} {i.Key}: {string.Join(' ', i.Messages)}"));
        }
    }

    [Fact]
    public async Task One_bad_entry_leaves_every_module_as_it_was()
    {
        _postgres.SkipIfUnavailable();
        var (_, group) = await CreateGroupAsync();
        var (_, email) = await CreatePersonAsync();
        var (package, keys) = FullPackage(group, email);

        // The last section imported, so everything before it has been saved in the transaction by then.
        package["automationRules"]![0]!["triggers"] = new JsonArray("workitem.exploded");
        var refused = await ImportAsync(Root, package, expected: HttpStatusCode.UnprocessableEntity);
        Assert.False(refused.Applied);
        var bad = Assert.Single(refused.Items, i => i.Outcome != PackageOutcome.Created);
        Assert.Equal(("automationRule", keys.Rule, PackageOutcome.Invalid), (bad.Kind, bad.Key, bad.Outcome));
        Assert.Contains("triggers", bad.Messages[0], StringComparison.Ordinal);

        foreach (var url in new[]
        {
            $"/api/v1/types/{keys.Type}", $"/api/v1/sla/calendars/{keys.Calendar}", $"/api/v1/sla/policies/{keys.Sla}", $"/api/v1/approval-policies/{keys.Policy}",
            $"/api/v1/catalog-items/{keys.Item}", $"/api/v1/commands/{keys.Command}", $"/api/v1/cmdb/commands/{keys.Command}",
        })
        {
            Assert.True((await Root.GetAsync(url)).StatusCode == HttpStatusCode.NotFound, url);
        }

        // Nor is there an audit trail of things that never happened.
        var audit = await Root.GetJsonAsync<JsonObject>("/api/v1/audit?entityType=sla.calendar&limit=100");
        Assert.DoesNotContain(keys.Calendar, audit.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Differences_conflict_unless_updating_and_wording_alone_is_no_difference()
    {
        _postgres.SkipIfUnavailable();
        var (_, group) = await CreateGroupAsync();
        var (_, email) = await CreatePersonAsync();
        var (package, keys) = FullPackage(group, email);
        Assert.True((await ImportAsync(Root, package)).Applied);
        var policyUrl = $"/api/v1/approval-policies/{keys.Policy}";
        var before = (await Root.GetAsync(policyUrl)).Headers.ETag;

        // Untrimmed names and an empty list for none are stored the same way, so nothing is written: an approval
        // policy that counted as edited would make approved items need approval again.
        package["approvalPolicies"]![0]!["name"] = " Packaged ";
        package["approvalPolicies"]![0]!["description"] = "";
        package["slaCalendars"]![0]!["hours"] = new JsonArray();
        var same = await ImportAsync(Root, package, "?mode=update");
        Assert.All(same.Items, i => Assert.True(i.Outcome == PackageOutcome.Unchanged, $"{i.Kind} {i.Key}: {string.Join(' ', i.Messages)}"));
        Assert.Equal(before, (await Root.GetAsync(policyUrl)).Headers.ETag);

        package["slaPolicies"]![0]!["resolutionMinutes"] = 30;
        package["catalogItems"]![0]!["tasks"]!.AsArray().RemoveAt(1);
        package["automationRules"]![0]!["isEnabled"] = true;
        var refused = await ImportAsync(Root, package, expected: HttpStatusCode.UnprocessableEntity);
        Assert.Equal(
            ["automationRule", "catalogItem", "slaPolicy"],
            refused.Items.Where(i => i.Outcome == PackageOutcome.Conflict).Select(i => i.Kind).Order(StringComparer.Ordinal));
        Assert.Contains("resolutionMinutes", refused.Items.Single(i => i.Kind == "slaPolicy").Messages[0], StringComparison.Ordinal);
        Assert.Equal(60, (int?)(await Root.GetJsonAsync<JsonObject>($"/api/v1/sla/policies/{keys.Sla}"))["resolutionMinutes"]);

        var updated = await ImportAsync(Root, package, "?mode=update");
        Assert.True(updated.Applied);
        Assert.Equal(3, updated.Items.Count(i => i.Outcome == PackageOutcome.Updated));
        Assert.Equal("Changes: tasks.", updated.Items.Single(i => i.Kind == "catalogItem").Messages[0]);
        Assert.Equal(30, (int?)(await Root.GetJsonAsync<JsonObject>($"/api/v1/sla/policies/{keys.Sla}"))["resolutionMinutes"]);

        // What a policy covers is fixed.
        package["approvalPolicies"]![0]!["coreTypeKey"] = "change";
        package["approvalPolicies"]![0]!["changeType"] = "normal";
        var moved = await ImportAsync(Root, package, "?mode=update&dryRun=true");
        Assert.Contains("coreTypeKey", Assert.Single(moved.Items, i => i.Outcome == PackageOutcome.Conflict).Messages[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_policy_can_be_replaced_and_retired_in_one_package()
    {
        _postgres.SkipIfUnavailable();
        var (_, group) = await CreateGroupAsync();
        var (_, email) = await CreatePersonAsync();
        var (package, keys) = FullPackage(group, email);
        Assert.True((await ImportAsync(Root, package)).Applied);

        // Listed first, but it can only be retired once the item has moved to the new one.
        var replacement = package["approvalPolicies"]![0]!.DeepClone();
        var newKey = Unique("appr");
        replacement["key"] = newKey;
        package["approvalPolicies"]![0]!["isActive"] = false;
        package["approvalPolicies"]!.AsArray().Add(replacement);
        package["catalogItems"]![0]!["approvalPolicyKey"] = newKey;
        var result = await ImportAsync(Root, package, "?mode=update");
        Assert.True(result.Applied);
        Assert.Equal(newKey, (string?)(await Root.GetJsonAsync<JsonObject>($"/api/v1/catalog-items/{keys.Item}"))["approvalPolicyKey"]);
        Assert.False((bool?)(await Root.GetJsonAsync<JsonObject>($"/api/v1/approval-policies/{keys.Policy}"))["isActive"]);
    }

    [Fact]
    public async Task Names_that_mean_nobody_here_are_refused()
    {
        _postgres.SkipIfUnavailable();
        var (_, unverified) = await CreatePersonAsync(verified: false);
        var (package, _) = FullPackage("no_such_team", unverified);
        var result = await ImportAsync(Root, package, "?dryRun=true");
        string Message(string kind) => string.Join(' ', result.Items.Single(i => i.Kind == kind && i.Outcome == PackageOutcome.Invalid).Messages);
        Assert.Contains("no_such_team", Message("rule"), StringComparison.Ordinal);
        Assert.Contains("no_such_team", Message("slaPolicy"), StringComparison.Ordinal);
        Assert.Contains("no_such_team", Message("command"), StringComparison.Ordinal);
        Assert.Contains("isn't verified", Message("approvalPolicy"), StringComparison.Ordinal);
        Assert.Contains("isn't verified", Message("automationRule"), StringComparison.Ordinal);

        // Another environment's ids are no better.
        var foreign = JsonNode.Parse($$"""
            {"formatVersion": 1, "approvalPolicies": [{"key": "{{Unique("appr")}}", "name": "Foreign", "coreTypeKey": "service_request",
              "stages": [{"key": "boss", "name": "Boss", "source": "Person", "person": "{{Guid.NewGuid()}}"}]}]}
            """)!;
        Assert.Contains("email address", Assert.Single((await ImportAsync(Root, foreign, "?dryRun=true")).Items).Messages[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_section_needs_its_own_permission()
    {
        _postgres.SkipIfUnavailable();
        var (_, group) = await CreateGroupAsync();
        var (_, email) = await CreatePersonAsync();
        var (package, keys) = FullPackage(group, email);

        // A Configuration Admin manages neither approvals nor automation; both are named, and dry runs are refused too.
        var refused = await ReadAsync(await ConfigAdmin.PostAsync($"{Package}/import?dryRun=true", package), HttpStatusCode.Forbidden);
        Assert.Contains("approvalPolicies (approvals.manage)", (string?)refused["detail"], StringComparison.Ordinal);
        Assert.Contains("automationRules (automation.manage)", (string?)refused["detail"], StringComparison.Ordinal);
        Assert.DoesNotContain("slaPolicies", (string?)refused["detail"], StringComparison.Ordinal);

        Assert.True((await ImportAsync(Root, package)).Applied);
        var exported = await ConfigAdmin.GetJsonAsync<JsonObject>(Package);
        Assert.Null(exported["approvalPolicies"]);
        Assert.Null(exported["automationRules"]);
        Assert.NotNull(exported["catalogItems"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await ConfigAdmin.GetAsync($"{Package}?sections=slaPolicies&sections=automationRules")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfigAdmin.GetAsync($"{Package}?sections=roles")).StatusCode);

        var only = await ConfigAdmin.GetJsonAsync<JsonObject>($"{Package}?sections=slaCalendars");
        Assert.Contains(keys.Calendar, only["slaCalendars"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Null(only["types"]);
        Assert.Null(only["slaPolicies"]);

        // Someone who can't see email addresses elsewhere doesn't get them here: the id stays, and still imports here.
        var automationAdmin = new ApiClient(_http!, Unique("auto"), "itsm-config-admins");
        await RoleSetup.AssignAsync(Root, automationAdmin, "automation_admin");
        var rules = await automationAdmin.GetJsonAsync<JsonObject>($"{Package}?sections=automationRules");
        Assert.DoesNotContain(email, rules.ToJsonString(), StringComparison.Ordinal);
        Assert.All((await ImportAsync(automationAdmin, rules, "?dryRun=true")).Items, i => Assert.Equal(PackageOutcome.Unchanged, i.Outcome));
    }

    [Fact]
    public async Task An_integration_can_check_approval_policies_but_not_change_them()
    {
        _postgres.SkipIfUnavailable();
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, "metadata.manage", "approvals.manage");
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        var pipeline = new ApiClient(_http!, $"svc-{clientId}", claims: $"idtyp=app;azp={clientId}");

        var package = await pipeline.GetJsonAsync<JsonObject>($"{Package}?sections=approvalPolicies");
        Assert.All((await ImportAsync(pipeline, package, "?mode=update&dryRun=true")).Items, i => Assert.Equal(PackageOutcome.Unchanged, i.Outcome));

        package["approvalPolicies"]![0]!["name"] = "Weakened";
        var refused = await ImportAsync(pipeline, package, "?mode=update", HttpStatusCode.UnprocessableEntity);
        Assert.Contains("managed by people", Assert.Single(refused.Items, i => i.Outcome != PackageOutcome.Unchanged).Messages[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Malformed_sections_are_refused_whole()
    {
        _postgres.SkipIfUnavailable();
        foreach (var section in new[]
        {
            """ "commands": [null] """,
            """ "slaCalendars": [{"name": "No key", "timeZone": "UTC"}] """,
            """ "slaCalendars": [{"key": "twice", "name": "A", "timeZone": "UTC"}, {"key": "twice", "name": "B", "timeZone": "UTC"}] """,
        })
        {
            var response = await Root.PostAsync($"{Package}/import", JsonNode.Parse($$"""{"formatVersion": 1, {{section}}}""")!);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{section}: {response.StatusCode}");
        }
    }
}
