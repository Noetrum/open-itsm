using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Metadata packages against real Postgres. One database stands in for two environments: an exported
/// package is re-keyed, so importing it is like importing into an environment that lacks it.
/// </summary>
public sealed class MetadataPackageTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public MetadataPackageTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = postgres.Host;
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient ConfigAdmin => new(_http!, "cfg-admin", "itsm-config-admins");

    private ApiClient Agent => new(_http!, "agent-1", "itsm-agents");

    private static readonly string[] ImpactOptions = ["low", "high"];

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..24];

    private async Task CreatedAsync(string url, object body)
    {
        var response = await ConfigAdmin.PostAsync(url, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>A list, a status list, and an incident subtype using both, with a rule and its own lifecycle.</summary>
    private async Task<(string List, string Statuses, string Type)> CreateSourceAsync()
    {
        var list = Unique("pkgarea");
        var statuses = Unique("pkgstat");
        var type = Unique("pkgtype");
        await CreatedAsync("/api/v1/lists", new { key = list, name = "Areas", items = new object[] { new { key = "net", label = "Network" }, new { key = "app", label = "Application" } } });
        await CreatedAsync("/api/v1/lists", new
        {
            key = statuses,
            name = "Statuses",
            items = new object[] { new { key = "open", label = "Open", stateCategory = "New" }, new { key = "closed", label = "Closed", stateCategory = "Closed" } },
        });
        await CreatedAsync("/api/v1/types", new { key = type, name = "Packaged Incident", parentKey = "incident", description = "Exported" });
        await CreatedAsync($"/api/v1/types/{type}/fields", new { key = "area", label = "Area", type = "Choice", listKey = list });
        await CreatedAsync($"/api/v1/types/{type}/fields", new { key = "impact", label = "Impact", type = "Choice", options = ImpactOptions, sortOrder = 1 });
        await CreatedAsync($"/api/v1/types/{type}/rules", new { ruleKey = "default_impact", kind = "Default", fieldKey = "impact", value = "low" });
        var lifecycle = await ConfigAdmin.PutAsync($"/api/v1/types/{type}/lifecycle", new
        {
            statusListKey = statuses,
            initialStatus = "open",
            transitions = new Dictionary<string, string[]> { ["open"] = ["closed"] },
        });
        Assert.True(lifecycle.IsSuccessStatusCode, await lifecycle.Content.ReadAsStringAsync(Ct));
        return (list, statuses, type);
    }

    /// <summary>The exported entries for the source keys, re-keyed as if for another environment.</summary>
    private async Task<(JsonObject Package, string List, string Statuses, string Type)> RekeyedPackageAsync()
    {
        var (list, statuses, type) = await CreateSourceAsync();
        var exported = await ConfigAdmin.GetJsonAsync<JsonObject>("/api/v1/metadata/package");
        var lists = exported["valueLists"]!.AsArray().Where(l => (string?)l!["key"] is { } k && (k == list || k == statuses));
        var types = exported["types"]!.AsArray().Where(t => (string?)t!["key"] == type);
        var package = new JsonObject
        {
            ["formatVersion"] = 1,
            ["valueLists"] = new JsonArray([.. lists.Select(l => l!.DeepClone())]),
            ["types"] = new JsonArray([.. types.Select(t => t!.DeepClone())]),
        };

        var (newList, newStatuses, newType) = (Unique("pkgarea"), Unique("pkgstat"), Unique("pkgtype"));
        var json = package.ToJsonString().Replace(list, newList, StringComparison.Ordinal)
            .Replace(statuses, newStatuses, StringComparison.Ordinal)
            .Replace(type, newType, StringComparison.Ordinal);
        return (JsonNode.Parse(json)!.AsObject(), newList, newStatuses, newType);
    }

    private async Task<(HttpStatusCode Status, MetadataImportResult Result)> ImportAsync(JsonObject package, bool dryRun = false, string? mode = null)
    {
        var query = $"dryRun={(dryRun ? "true" : "false")}{(mode is null ? string.Empty : $"&mode={mode}")}";
        var response = await ConfigAdmin.PostAsync($"/api/v1/metadata/package/import?{query}", package);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.UnprocessableEntity, body);
        return (response.StatusCode, (await response.Content.ReadFromJsonAsync<MetadataImportResult>(ApiClient.Json, Ct))!);
    }

    [Fact]
    public async Task An_exported_package_imports_into_an_environment_without_it_and_again_without_changes()
    {
        _postgres.SkipIfUnavailable();
        var (package, list, statuses, type) = await RekeyedPackageAsync();

        var (dryStatus, dry) = await ImportAsync(package, dryRun: true);
        Assert.Equal(HttpStatusCode.OK, dryStatus);
        Assert.False(dry.Applied);
        Assert.All(dry.Items, i => Assert.Equal(PackageOutcome.Created, i.Outcome));
        Assert.Equal(
            ["field", "field", "lifecycle", "rule", "type", "valueList", "valueList"],
            dry.Items.Select(i => i.Kind).Order(StringComparer.Ordinal));
        Assert.Equal(HttpStatusCode.NotFound, (await ConfigAdmin.GetAsync($"/api/v1/types/{type}")).StatusCode);

        var (status, imported) = await ImportAsync(package);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(imported.Applied);

        var created = await ConfigAdmin.GetJsonAsync<ResolvedTypeDto>($"/api/v1/types/{type}");
        Assert.Equal("Packaged Incident", created.Name);
        Assert.Equal("incident", created.ParentKey);
        Assert.Equal(["area", "impact"], created.Fields.Where(f => f.DeclaredOn == type).Select(f => f.Key));
        Assert.Equal(list, created.Fields.Single(f => f.Key == "area").ListKey);
        Assert.Contains(created.Rules, r => r.RuleKey == "default_impact" && r.DeclaredOn == type);
        Assert.Equal(statuses, created.Lifecycle!.StatusListKey);
        Assert.Equal(["closed"], created.Lifecycle.Transitions["open"]);

        // Records of the imported type follow its rules and lifecycle.
        var item = await ConfigAdmin.PostAsync("/api/v1/work-items", new { typeKey = type, title = "Imported type works", ext = new { area = "net" } });
        var itemBody = await item.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct);
        Assert.True(item.StatusCode == HttpStatusCode.Created, itemBody?.ToJsonString());
        Assert.Equal("low", (string?)itemBody!["ext"]!["impact"]);
        Assert.Equal("open", (string?)itemBody["status"]);

        var (againStatus, again) = await ImportAsync(package);
        Assert.Equal(HttpStatusCode.OK, againStatus);
        Assert.True(again.Applied);
        Assert.All(again.Items, i => Assert.Equal(PackageOutcome.Unchanged, i.Outcome));
    }

    [Fact]
    public async Task A_conflict_refuses_the_whole_package_and_lists_only_gain_values()
    {
        _postgres.SkipIfUnavailable();
        var (package, list, _, type) = await RekeyedPackageAsync();
        Assert.True((await ImportAsync(package)).Result.Applied);

        // A new value and a relabel are merged into the existing list; a changed field label conflicts.
        var areas = package["valueLists"]!.AsArray().Single(l => (string?)l!["key"] == list)!;
        areas["items"]!.AsArray().Add(new JsonObject { ["key"] = "db", ["label"] = "Database", ["sortOrder"] = 30, ["isActive"] = true });
        areas["items"]![0]!["label"] = "Networking";
        package["types"]![0]!["fields"]!.AsArray().Single(f => (string?)f!["key"] == "impact")!["label"] = "Business impact";
        var extra = Unique("pkgnew");
        package["valueLists"]!.AsArray().Add(new JsonObject { ["key"] = extra, ["name"] = "New", ["items"] = new JsonArray(new JsonObject { ["key"] = "a", ["label"] = "A" }) });

        var (status, refused) = await ImportAsync(package);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.False(refused.Applied);
        var conflict = Assert.Single(refused.Items, i => i.Outcome == PackageOutcome.Conflict);
        Assert.Equal(("field", $"{type}.impact"), (conflict.Kind, conflict.Key));
        Assert.Contains("label", conflict.Messages[0], StringComparison.Ordinal);
        Assert.Equal(PackageOutcome.Updated, refused.Items.Single(i => i.Key == list).Outcome);
        Assert.Equal(HttpStatusCode.NotFound, (await ConfigAdmin.GetAsync($"/api/v1/lists/{extra}")).StatusCode);
        Assert.Equal("Network", (await ConfigAdmin.GetJsonAsync<ValueListDto>($"/api/v1/lists/{list}")).Values.Single(v => v.Key == "net").Label);

        // Deactivating a value isn't imported either: it changes what records may hold.
        areas["items"]![1]!["isActive"] = false;
        var deactivated = (await ImportAsync(package, dryRun: true)).Result.Items.Single(i => i.Key == list);
        Assert.Equal(PackageOutcome.Conflict, deactivated.Outcome);
        Assert.Contains("value app", deactivated.Messages[0], StringComparison.Ordinal);

        // Without the conflicting edits the rest applies; the value the package leaves out stays where it was.
        package["types"]![0]!["fields"]!.AsArray().Single(f => (string?)f!["key"] == "impact")!["label"] = "Impact";
        areas["items"]!.AsArray().RemoveAt(1);
        var (appliedStatus, applied) = await ImportAsync(package);
        Assert.Equal(HttpStatusCode.OK, appliedStatus);
        Assert.True(applied.Applied);
        var merged = await ConfigAdmin.GetJsonAsync<ValueListDto>($"/api/v1/lists/{list}");
        Assert.Equal(["net", "app", "db"], merged.Values.Select(v => v.Key));
        Assert.Equal("Networking", merged.Values[0].Label);
        Assert.Equal(HttpStatusCode.OK, (await ConfigAdmin.GetAsync($"/api/v1/lists/{extra}")).StatusCode);
    }

    [Fact]
    public async Task Update_mode_takes_the_packages_definitions_but_never_deletes_or_changes_what_a_field_holds()
    {
        _postgres.SkipIfUnavailable();
        var (package, list, _, type) = await RekeyedPackageAsync();
        Assert.True((await ImportAsync(package)).Result.Applied);

        var areas = package["valueLists"]!.AsArray().Single(l => (string?)l!["key"] == list)!;
        areas["name"] = "Areas v2";
        areas["items"]![1]!["isActive"] = false;
        areas["items"]!.AsArray().RemoveAt(0);
        var packagedType = package["types"]![0]!;
        packagedType["rules"]![0]!["value"] = "high";
        packagedType["lifecycle"]!["transitions"]!["closed"] = new JsonArray("open");
        var impact = packagedType["fields"]!.AsArray().Single(f => (string?)f!["key"] == "impact")!;
        impact["label"] = "Business impact";
        impact["options"] = new JsonArray("low");

        // A removed option is refused, so nothing is applied, but the report shows what update mode would change.
        var (status, refused) = await ImportAsync(package, mode: "update");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Equal(PackageImportMode.Update, refused.Mode);
        var field = Assert.Single(refused.Items, i => i.Outcome is PackageOutcome.Conflict or PackageOutcome.Invalid);
        Assert.Equal($"{type}.impact", field.Key);
        Assert.Contains("can't be removed", field.Messages[0], StringComparison.Ordinal);

        // So is a change to what the field holds.
        impact["type"] = "Text";
        impact["options"] = null;
        var retyped = (await ImportAsync(package, dryRun: true, mode: "update")).Result.Items.Single(i => i.Key == $"{type}.impact");
        Assert.Equal(PackageOutcome.Conflict, retyped.Outcome);
        Assert.Contains("can't be changed once created", retyped.Messages[0], StringComparison.Ordinal);
        impact["type"] = "Choice";
        impact["options"] = new JsonArray([.. ImpactOptions.Select(o => (JsonNode)o)]);
        var listResult = refused.Items.Single(i => i.Key == list);
        Assert.Equal(PackageOutcome.Updated, listResult.Outcome);
        Assert.Contains("value app", listResult.Messages[0], StringComparison.Ordinal);
        Assert.Equal(PackageOutcome.Updated, refused.Items.Single(i => i.Key == $"{type}.default_impact").Outcome);
        Assert.Equal(PackageOutcome.Updated, refused.Items.Single(i => (i.Kind, i.Key) == ("lifecycle", type)).Outcome);
        Assert.Equal("Areas", (await ConfigAdmin.GetJsonAsync<ValueListDto>($"/api/v1/lists/{list}")).Name);

        // The same package in the default mode refuses the list, rule and lifecycle changes too.
        var added = (await ImportAsync(package, dryRun: true)).Result;
        Assert.Equal(PackageImportMode.Add, added.Mode);
        Assert.Equal(4, added.Items.Count(i => i.Outcome == PackageOutcome.Conflict));

        packagedType["name"] = "Renamed Incident";
        var (appliedStatus, applied) = await ImportAsync(package, mode: "update");
        Assert.Equal(HttpStatusCode.OK, appliedStatus);
        Assert.True(applied.Applied);
        var updated = await ConfigAdmin.GetJsonAsync<ValueListDto>($"/api/v1/lists/{list}");
        Assert.Equal("Areas v2", updated.Name);
        Assert.Equal([("net", true), ("app", false)], updated.Values.Select(v => (v.Key, v.IsActive)));
        Assert.Equal("high", (string?)(await ConfigAdmin.GetJsonAsync<JsonObject>($"/api/v1/types/{type}/rules/default_impact"))["value"]);
        var lifecycle = await ConfigAdmin.GetJsonAsync<JsonObject>($"/api/v1/types/{type}/lifecycle");
        Assert.Equal("open", (string?)lifecycle["transitions"]!["closed"]![0]);

        var changedType = await ConfigAdmin.GetJsonAsync<ResolvedTypeDto>($"/api/v1/types/{type}");
        Assert.Equal("Renamed Incident", changedType.Name);
        Assert.Equal("Business impact", changedType.Fields.Single(f => f.Key == "impact").Label);

        // A rule's kind never changes, and only the two modes are accepted.
        packagedType["rules"]![0]!["kind"] = "Validation";
        var kindChange = (await ImportAsync(package, dryRun: true, mode: "update")).Result.Items.Single(i => i.Key == $"{type}.default_impact");
        Assert.Equal(PackageOutcome.Conflict, kindChange.Outcome);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfigAdmin.PostAsync("/api/v1/metadata/package/import?mode=replace", package)).StatusCode);
    }

    [Fact]
    public async Task Entries_are_checked_like_the_api_calls_that_create_them()
    {
        _postgres.SkipIfUnavailable();
        var type = Unique("pkgbad");
        var package = JsonNode.Parse($$"""
            {
              "formatVersion": 1,
              "types": [
                { "key": "{{type}}_child", "name": "Child", "parentKey": "{{type}}",
                  "rules": [ { "ruleKey": "needs_size", "kind": "Validation", "isDisabled": true } ] },
                { "key": "{{type}}", "name": "Parent", "parentKey": "incident",
                  "fields": [ { "key": "size", "label": "Size", "type": "WholeNumber" } ],
                  "rules": [
                    { "ruleKey": "needs_size", "kind": "Validation", "condition": { ">": [ { "var": "ext.size" }, 0 ] }, "message": "Give a size." },
                    { "ruleKey": "bad", "kind": "Default", "fieldKey": "missing", "value": 1 }
                  ] }
              ]
            }
            """)!.AsObject();

        var (dryStatus, dry) = await ImportAsync(package, dryRun: true);
        Assert.Equal(HttpStatusCode.OK, dryStatus);
        var invalid = Assert.Single(dry.Items, i => i.Outcome == PackageOutcome.Invalid);
        Assert.Equal($"{type}.bad", invalid.Key);
        Assert.Contains("missing", invalid.Messages[0], StringComparison.Ordinal);

        // The child is listed before its parent but still checked after it, so it can disable the parent's rule.
        Assert.Equal(PackageOutcome.Created, dry.Items.Single(i => i.Key == $"{type}_child").Outcome);
        Assert.Equal(PackageOutcome.Created, dry.Items.Single(i => i.Key == $"{type}_child.needs_size").Outcome);

        var (status, _) = await ImportAsync(package);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Equal(HttpStatusCode.NotFound, (await ConfigAdmin.GetAsync($"/api/v1/types/{type}")).StatusCode);

        var keyless = JsonNode.Parse("""{"formatVersion": 1, "types": [{"name": "x", "parentKey": "incident"}]}""")!;
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfigAdmin.PostAsync("/api/v1/metadata/package/import", keyless)).StatusCode);

        package["formatVersion"] = 2;
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfigAdmin.PostAsync("/api/v1/metadata/package/import", package)).StatusCode);
    }

    [Fact]
    public async Task Only_metadata_managers_export_and_import()
    {
        _postgres.SkipIfUnavailable();
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.GetAsync("/api/v1/metadata/package")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync("/api/v1/metadata/package/import", new { formatVersion = 1 })).StatusCode);
    }

    [Fact]
    public async Task Translations_travel_with_a_package_and_one_without_them_leaves_them_alone()
    {
        _postgres.SkipIfUnavailable();
        var (package, list, _, type) = await RekeyedPackageAsync();
        var without = package.DeepClone().AsObject();
        JsonObject Impact(JsonObject from) => from["types"]![0]!["fields"]!.AsArray().Single(f => (string?)f!["key"] == "impact")!.AsObject();
        JsonObject Network(JsonObject from) => from["valueLists"]!.AsArray().Single(l => (string?)l!["key"] == list)!["items"]![0]!.AsObject();
        Impact(package)["translations"] = JsonNode.Parse("""{"de": {"label": "Auswirkung", "options": {"low": "gering"}}}""");
        Network(package)["translations"] = JsonNode.Parse("""{"de": "Netzwerk"}""");
        Assert.True((await ImportAsync(package)).Result.Applied);

        async Task AssertGermanAsync(string label, string option, string value)
        {
            var fields = (await ConfigAdmin.GetJsonAsync<ResolvedTypeDto>($"/api/v1/types/{type}")).Fields;
            var impact = fields.Single(f => f.Key == "impact");
            Assert.Equal(label, impact.Translations!["de"].Label);
            Assert.Equal(option, impact.Choices.Single(c => c.Key == "low").Translations!["de"]);
            Assert.Equal(value, fields.Single(f => f.Key == "area").Choices.Single(c => c.Key == "net").Translations!["de"]);
        }

        await AssertGermanAsync("Auswirkung", "gering", "Netzwerk");
        Assert.All((await ImportAsync(package)).Result.Items, i => Assert.Equal(PackageOutcome.Unchanged, i.Outcome));
        Assert.All((await ImportAsync(without, mode: "Update")).Result.Items, i => Assert.Equal(PackageOutcome.Unchanged, i.Outcome));
        await AssertGermanAsync("Auswirkung", "gering", "Netzwerk");

        // The next export has them, and a changed one is a difference like any other.
        var exported = await ConfigAdmin.GetJsonAsync<JsonObject>("/api/v1/metadata/package");
        var exportedType = exported["types"]!.AsArray().Single(t => (string?)t!["key"] == type)!;
        Assert.Equal("Auswirkung", (string?)exportedType["fields"]!.AsArray().Single(f => (string?)f!["key"] == "impact")!["translations"]!["de"]!["label"]);
        Impact(package)["translations"]!["de"]!["label"] = "Folgen";
        Network(package)["translations"]!["de"] = "Netz";
        var refused = (await ImportAsync(package)).Result;
        Assert.Contains("translations", Assert.Single(refused.Items, i => i.Outcome == PackageOutcome.Conflict).Messages[0], StringComparison.Ordinal);
        Assert.True((await ImportAsync(package, mode: "Update")).Result.Applied);
        await AssertGermanAsync("Folgen", "gering", "Netz");
    }
}
