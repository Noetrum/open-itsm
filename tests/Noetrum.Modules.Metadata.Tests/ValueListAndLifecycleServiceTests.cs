using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Rules;
using Noetrum.Modules.Metadata.Validation;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Metadata.Tests;

/// <summary>Service rules against EF InMemory. Row versions and SQL behaviour are covered by the Postgres integration tests.</summary>
public sealed class ValueListAndLifecycleServiceTests : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private readonly AsyncServiceScope _scope;

    public ValueListAndLifecycleServiceTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero)))
            .AddDbContext<MetadataDbContext>(o => o.UseInMemoryDatabase(database))
            .AddSingleton(JsonLogicEvaluator.CreateDefault())
            .AddSingleton<RecordValidator>()
            .AddSingleton<RuleEngine>()
            .AddSingleton<TypeRegistry>()
            .AddSingleton<ITypeSchemaService, TypeSchemaService>()
            .AddScoped<MetadataService>()
            .AddScoped<ValueListService>()
            .AddScoped<LifecycleService>()
            .BuildServiceProvider();
        _scope = _services.CreateAsyncScope();
    }

    private ValueListService Lists => _scope.ServiceProvider.GetRequiredService<ValueListService>();

    private LifecycleService Lifecycles => _scope.ServiceProvider.GetRequiredService<LifecycleService>();

    private MetadataService Metadata => _scope.ServiceProvider.GetRequiredService<MetadataService>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _services.DisposeAsync();
    }

    private static ValueListItemRequest Item(string key, string? label = null, bool active = true, StateCategory? category = null) =>
        new(key, label ?? key.ToUpperInvariant(), null, active, category);

    private static readonly ValueListItemRequest[] TriageItems =
    [
        new("triage", "Triage", 10, true, StateCategory.New),
        new("working", "Working", 20, true, StateCategory.Active),
        new("done", "Done", 30, true, StateCategory.Closed),
    ];

    private static readonly Dictionary<string, IReadOnlyList<string>> TriageTransitions = new()
    {
        ["triage"] = ["working"],
        ["working"] = ["done"],
    };

    private async Task<VersionedValueList> CreateListAsync(string key, params ValueListItemRequest[] items)
    {
        var result = await Lists.CreateAsync(new CreateValueListRequest(key, key, null, items), Ct);
        Assert.True(result.IsSuccess, string.Join("; ", result.Error?.Errors.SelectMany(e => e.Value) ?? []));
        return result.Value!;
    }

    private static string ETag(ulong? version) => EntityTag.Format(version ?? 0);

    [Fact]
    public async Task Lists_can_be_created_read_and_listed_alongside_core_lists()
    {
        await CreateListAsync("severities", Item("low", "Low"), Item("high", "High"));

        var all = await Lists.ListAsync(Ct);
        var read = await Lists.GetAsync("severities", Ct);
        var core = await Lists.GetAsync(CoreValueLists.WorkItemStatus, Ct);

        Assert.Equal([("severities", false, 2), (CoreValueLists.WorkItemStatus, true, 5)], all.Select(l => (l.Key, l.IsCore, l.ValueCount)));
        Assert.Equal(["Low", "High"], read!.List.Values.Select(v => v.Label));
        Assert.NotNull(read.Version);
        Assert.Null(core!.Version);
        Assert.Null(await Lists.GetAsync("nope", Ct));
    }

    public static TheoryData<CreateValueListRequest, string> InvalidLists => new()
    {
        { new("Bad Key", "n", null, [Item("a")]), "key" },
        { new("ok_list", "", null, [Item("a")]), "name" },
        { new("ok_list", "n", null, []), "items" },
        { new("ok_list", "n", null, null), "items" },
        { new("ok_list", "n", null, [Item("Not Ok")]), "items[0].key" },
        { new("ok_list", "n", null, [Item("a", label: " ")]), "items[0].label" },
        { new("ok_list", "n", null, [Item("a", label: new string('x', 101))]), "items[0].label" },
        { new("ok_list", "n", null, [Item("a", category: (StateCategory)42)]), "items[0].stateCategory" },
        { new("ok_list", "n", null, [Item("a"), Item("a", "Other")]), "items" },
        { new("ok_list", "n", null, [Item("a", "Same"), Item("b", "same")]), "items" },
        { new("ok_list", "n", null, [.. Enumerable.Range(0, 501).Select(i => Item($"v{i}"))]), "items" },
    };

    [Theory]
    [MemberData(nameof(InvalidLists))]
    public async Task Invalid_lists_are_rejected(CreateValueListRequest request, string errorField)
    {
        var result = await Lists.CreateAsync(request, Ct);

        Assert.Equal(MetadataErrorKind.Validation, result.Error?.Kind);
        Assert.Contains(errorField, result.Error!.Errors.Keys);
    }

    [Fact]
    public async Task List_keys_are_unique_and_core_keys_are_reserved()
    {
        await CreateListAsync("severities", Item("low"));

        var duplicate = await Lists.CreateAsync(new CreateValueListRequest("severities", "x", null, [Item("a")]), Ct);
        var core = await Lists.CreateAsync(new CreateValueListRequest(CoreValueLists.WorkItemStatus, "x", null, [Item("a")]), Ct);

        Assert.Equal(MetadataErrorKind.Conflict, duplicate.Error?.Kind);
        Assert.Equal(MetadataErrorKind.Conflict, core.Error?.Kind);
    }

    [Fact]
    public async Task Updates_relabel_reorder_deactivate_and_add_but_never_remove_values()
    {
        var created = await CreateListAsync("severities", Item("low", "Low"), Item("high", "High"));

        var removed = await Lists.UpdateAsync("severities", new UpdateValueListRequest("Severities", null, [Item("low", "Low")]), ETag(created.Version), Ct);
        var updated = await Lists.UpdateAsync(
            "severities",
            new UpdateValueListRequest("Severities", "How bad", [new("high", "Major", 1), new("low", "Minor", 2, IsActive: false), new("mid", "Moderate", 3)]),
            ETag(created.Version),
            Ct);

        Assert.Contains("deactivate them instead: high", removed.Error!.Errors["items"][0], StringComparison.Ordinal);
        Assert.True(updated.IsSuccess);
        Assert.Equal([("high", "Major", true), ("low", "Minor", false), ("mid", "Moderate", true)], updated.Value!.List.Values.Select(v => (v.Key, v.Label, v.IsActive)));
        Assert.Equal(("Severities", "How bad"), (updated.Value.List.Name, updated.Value.List.Description));
    }

    [Fact]
    public async Task Writes_need_the_current_etag_and_core_lists_are_read_only()
    {
        var created = await CreateListAsync("severities", Item("low"));
        var request = new UpdateValueListRequest("x", null, [Item("low")]);

        var missing = await Lists.UpdateAsync("severities", request, null, Ct);
        var stale = await Lists.UpdateAsync("severities", request, EntityTag.Format((created.Version ?? 0) + 1), Ct);
        var core = await Lists.UpdateAsync(CoreValueLists.WorkItemStatus, request, "\"0\"", Ct);
        var deleteCore = await Lists.DeleteAsync(CoreValueLists.WorkItemStatus, "\"0\"", Ct);
        var unknown = await Lists.DeleteAsync("nope", "\"0\"", Ct);

        Assert.Equal(MetadataErrorKind.PreconditionRequired, missing.Error?.Kind);
        Assert.Equal(MetadataErrorKind.PreconditionFailed, stale.Error?.Kind);
        Assert.Equal(MetadataErrorKind.Conflict, core.Error?.Kind);
        Assert.Equal(MetadataErrorKind.Conflict, deleteCore.Error?.Kind);
        Assert.Equal(MetadataErrorKind.NotFound, unknown.Error?.Kind);
    }

    [Fact]
    public async Task Lists_in_use_cannot_be_deleted()
    {
        var created = await CreateListAsync("severities", Item("low"));
        await CreateListAsync("unused", Item("a"));
        Assert.True((await Metadata.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("severity", "Severity", FieldType.Choice, ListKey: "severities"), Ct)).IsSuccess);

        var inUse = await Lists.DeleteAsync("severities", ETag(created.Version), Ct);
        var unused = await Lists.DeleteAsync("unused", ETag((await Lists.GetAsync("unused", Ct))!.Version), Ct);

        Assert.Equal(MetadataErrorKind.Conflict, inUse.Error?.Kind);
        Assert.Contains("field incident.severity", inUse.Error!.Errors["key"][0], StringComparison.Ordinal);
        Assert.True(unused.IsSuccess);
        Assert.Null(await Lists.GetAsync("unused", Ct));
    }

    [Fact]
    public async Task List_backed_fields_expose_their_choices()
    {
        await CreateListAsync("severities", Item("low", "Low"), Item("old", "Old", active: false));

        var added = await Metadata.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("severity", "Severity", FieldType.Choice, ListKey: "severities"), Ct);
        var inline = await Metadata.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("size", "Size", FieldType.Choice, Options: ["s", "m"]), Ct);

        var field = added.Value!.Fields.Single(f => f.Key == "severity");
        Assert.Equal("severities", field.ListKey);
        Assert.Empty(field.Options);
        Assert.Equal([new ChoiceDto("low", "Low", true), new ChoiceDto("old", "Old", false)], field.Choices);
        Assert.Equal([new ChoiceDto("s", "s", true), new ChoiceDto("m", "m", true)], inline.Value!.Fields.Single(f => f.Key == "size").Choices);
        Assert.Null(inline.Value.Fields.Single(f => f.Key == "size").ListKey);
    }

    public static TheoryData<AddFieldRequest, string> InvalidListFields => new()
    {
        { new("f", "F", FieldType.Choice, ListKey: "nope"), "listKey" },
        { new("ff", "F", FieldType.Text, ListKey: "severities"), "listKey" },
        { new("fff", "F", FieldType.Choice, Options: ["a"], ListKey: "severities"), "options" },
        { new("ffff", "F", FieldType.Choice), "options" },
    };

    [Theory]
    [MemberData(nameof(InvalidListFields))]
    public async Task List_backed_fields_are_validated(AddFieldRequest request, string errorField)
    {
        await CreateListAsync("severities", Item("low"));

        var result = await Metadata.AddFieldAsync(CoreTypes.Incident, request, Ct);

        Assert.Contains(errorField, result.Error!.Errors.Keys);
    }

    [Fact]
    public async Task Allowed_options_rules_check_list_keys()
    {
        await CreateListAsync("severities", Item("low"), Item("high"));
        await Metadata.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("severity", "Severity", FieldType.Choice, ListKey: "severities"), Ct);

        var ok = await Metadata.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("only_high", FieldKey: "severity", Kind: RuleKind.AllowedOptions, AllowedOptions: ["high"]), Ct);
        var bad = await Metadata.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("bad_option", FieldKey: "severity", Kind: RuleKind.AllowedOptions, AllowedOptions: ["HIGH"]), Ct);

        Assert.True(ok.IsSuccess);
        Assert.Contains("allowedOptions", bad.Error!.Errors.Keys);
    }

    [Fact]
    public async Task Types_show_the_core_lifecycle_until_they_declare_one()
    {
        var read = await Lifecycles.GetAsync(CoreTypes.Incident, Ct);
        var type = await Metadata.GetTypeAsync(CoreTypes.Incident, Ct);
        var server = await Lifecycles.GetAsync(CoreTypes.Server, Ct);
        var unknown = await Lifecycles.GetAsync("nope", Ct);

        Assert.Equal((CoreTypes.WorkItem, true, CoreValueLists.WorkItemStatus, CoreStatuses.New), (read.Value!.Lifecycle.DeclaredOn, read.Value.Lifecycle.IsCore, read.Value.Lifecycle.StatusListKey, read.Value.Lifecycle.InitialStatus));
        Assert.Null(read.Value.Version);
        Assert.Equal(read.Value.Lifecycle.Statuses, type!.Lifecycle!.Statuses);
        Assert.Equal(MetadataErrorKind.NotFound, server.Error?.Kind);
        Assert.Equal(MetadataErrorKind.NotFound, unknown.Error?.Kind);
    }

    [Fact]
    public async Task A_declared_lifecycle_applies_to_the_type_and_its_descendants_until_deleted()
    {
        await CreateListAsync("triage_statuses", TriageItems);
        Assert.True((await Metadata.CreateTypeAsync(new CreateTypeRequest("security_incident", "Security Incident", CoreTypes.Incident), Ct)).IsSuccess);

        var set = await Lifecycles.SetAsync(CoreTypes.Incident, new SetLifecycleRequest("triage_statuses", "triage", TriageTransitions), null, Ct);
        var child = await Lifecycles.GetAsync("security_incident", Ct);
        var schema = await _scope.ServiceProvider.GetRequiredService<ITypeSchemaService>().GetLifecycleAsync("security_incident", Ct);

        Assert.True(set.IsSuccess);
        Assert.NotNull(set.Value!.Version);
        Assert.Equal((CoreTypes.Incident, false), (child.Value!.Lifecycle.DeclaredOn, child.Value.Lifecycle.IsCore));
        Assert.Null(child.Value.Version);
        Assert.Equal("triage", schema!.InitialStatus);
        Assert.Equal(new StatusInfo("working", "Working", StateCategory.Active, true), schema.Find("working"));
        Assert.True(schema.CanTransition("triage", "working"));
        Assert.Equal(["lifecycle of incident"], (await Lists.GetAsync("triage_statuses", Ct))!.List.UsedBy);

        var deleted = await Lifecycles.DeleteAsync(CoreTypes.Incident, ETag(set.Value.Version), Ct);
        var after = await Lifecycles.GetAsync("security_incident", Ct);

        Assert.True(deleted.IsSuccess);
        Assert.True(after.Value!.Lifecycle.IsCore);
    }

    [Fact]
    public async Task Replacing_a_lifecycle_needs_its_etag()
    {
        await CreateListAsync("triage_statuses", TriageItems);
        var request = new SetLifecycleRequest("triage_statuses", "triage", TriageTransitions);

        var conditionalCreate = await Lifecycles.SetAsync(CoreTypes.Incident, request, "\"5\"", Ct);
        var created = await Lifecycles.SetAsync(CoreTypes.Incident, request, null, Ct);
        var missing = await Lifecycles.SetAsync(CoreTypes.Incident, request, null, Ct);
        var stale = await Lifecycles.SetAsync(CoreTypes.Incident, request, EntityTag.Format((created.Value!.Version ?? 0) + 1), Ct);
        var replaced = await Lifecycles.SetAsync(CoreTypes.Incident, request with { InitialStatus = "working" }, ETag(created.Value.Version), Ct);
        var deleteMissing = await Lifecycles.DeleteAsync(CoreTypes.Problem, "\"0\"", Ct);

        Assert.Equal(MetadataErrorKind.PreconditionFailed, conditionalCreate.Error?.Kind);
        Assert.Equal(MetadataErrorKind.PreconditionRequired, missing.Error?.Kind);
        Assert.Equal(MetadataErrorKind.PreconditionFailed, stale.Error?.Kind);
        Assert.Equal("working", replaced.Value!.Lifecycle.InitialStatus);
        Assert.Equal(MetadataErrorKind.NotFound, deleteMissing.Error?.Kind);
    }

    public static TheoryData<string, SetLifecycleRequest, string> InvalidLifecycles => new()
    {
        { CoreTypes.Server, new("triage_statuses", "triage"), "typeKey" },
        { CoreTypes.Incident, new("nope", "triage"), "statusListKey" },
        { CoreTypes.Incident, new("plain", "a"), "statusListKey" },
        { CoreTypes.Incident, new("triage_statuses", "done"), "initialStatus" },
        { CoreTypes.Incident, new("triage_statuses", "triage", new Dictionary<string, IReadOnlyList<string>> { ["triage"] = ["nope"] }), "transitions" },
    };

    [Theory]
    [MemberData(nameof(InvalidLifecycles))]
    public async Task Invalid_lifecycles_are_rejected(string typeKey, SetLifecycleRequest request, string errorField)
    {
        await CreateListAsync("triage_statuses", TriageItems);
        await CreateListAsync("plain", Item("a"));

        var result = await Lifecycles.SetAsync(typeKey, request, null, Ct);

        Assert.Equal(MetadataErrorKind.Validation, result.Error?.Kind);
        Assert.Contains(errorField, result.Error!.Errors.Keys);
    }

    [Fact]
    public async Task List_changes_cannot_break_a_lifecycle_or_recategorise_its_statuses()
    {
        var list = await CreateListAsync("triage_statuses", TriageItems);
        Assert.True((await Lifecycles.SetAsync(CoreTypes.Incident, new SetLifecycleRequest("triage_statuses", "triage", TriageTransitions), null, Ct)).IsSuccess);
        var etag = ETag(list.Version);

        var deactivateInitial = await Lists.UpdateAsync("triage_statuses", new("t", null, [TriageItems[0] with { IsActive = false }, TriageItems[1], TriageItems[2]]), etag, Ct);
        var recategorise = await Lists.UpdateAsync("triage_statuses", new("t", null, [TriageItems[0], TriageItems[1] with { StateCategory = StateCategory.Pending }, TriageItems[2]]), etag, Ct);
        var uncategorisedNew = await Lists.UpdateAsync("triage_statuses", new("t", null, [.. TriageItems, Item("extra")]), etag, Ct);
        var fine = await Lists.UpdateAsync("triage_statuses", new("t", null, [.. TriageItems, Item("extra", category: StateCategory.Pending)]), etag, Ct);

        Assert.Contains("inactive", deactivateInitial.Error!.Errors["items"][0], StringComparison.Ordinal);
        Assert.Contains("can't change: working", recategorise.Error!.Errors["items"][0], StringComparison.Ordinal);
        Assert.Contains("state category", uncategorisedNew.Error!.Errors["items"][0], StringComparison.Ordinal);
        Assert.True(fine.IsSuccess);
    }

    [Fact]
    public async Task Lifecycle_warnings_show_on_the_type()
    {
        await CreateListAsync("triage_statuses", TriageItems);

        await Lifecycles.SetAsync(CoreTypes.Incident, new SetLifecycleRequest("triage_statuses", "triage", new Dictionary<string, IReadOnlyList<string>> { ["triage"] = ["working"] }), null, Ct);
        var type = await Metadata.GetTypeAsync(CoreTypes.Incident, Ct);

        Assert.Equal([TypeWarnings.UnreachableStatus, TypeWarnings.NoFinalStatus], type!.Warnings.Select(w => w.Code));
    }

    [Fact]
    public async Task Validation_endpoint_checks_list_values_against_the_previous_record()
    {
        await CreateListAsync("severities", Item("low"), Item("old", active: false));
        await Metadata.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("severity", "Severity", FieldType.Choice, ListKey: "severities"), Ct);
        var record = JsonNode.Parse("""{"title": "t", "priority": 3, "ext": {"severity": "old"}}""")!.AsObject();

        var create = await Metadata.ValidateRecordAsync(CoreTypes.Incident, new ValidateRecordRequest(record), Ct);
        var keep = await Metadata.ValidateRecordAsync(CoreTypes.Incident, new ValidateRecordRequest(record, record.DeepClone().AsObject()), Ct);

        Assert.Contains(create.Value!.Errors, e => e.Path == "ext.severity");
        Assert.True(keep.Value!.IsValid);
    }

    private static Dictionary<string, string> Texts(string language, string text) => new() { [language] = text };

    private async Task<VersionedField> ReadSizeAsync() => (await Metadata.GetFieldAsync(CoreTypes.Incident, "size", Ct))!;

    [Fact]
    public async Task Value_translations_are_kept_until_something_else_is_sent()
    {
        var created = await CreateListAsync("severities", Item("low", "Low") with { Translations = new Dictionary<string, string> { ["de"] = " Niedrig ", ["fr"] = " " } }, Item("high", "High"));
        Assert.Equal(Texts("de", "Niedrig"), created.List.Values[0].Translations);
        Assert.Null(created.List.Values[1].Translations);

        var added = await Metadata.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("severity", "Severity", FieldType.Choice, ListKey: "severities"), Ct);
        Assert.Equal(Texts("de", "Niedrig"), added.Value!.Fields.Single(f => f.Key == "severity").Choices[0].Translations);

        var kept = await Lists.UpdateAsync("severities", new UpdateValueListRequest("Severities", null, [Item("low", "Lowest"), Item("high", "High")]), ETag(created.Version), Ct);
        Assert.Equal(Texts("de", "Niedrig"), kept.Value!.List.Values[0].Translations);

        var cleared = await Lists.UpdateAsync(
            "severities", new UpdateValueListRequest("Severities", null, [Item("low", "Lowest") with { Translations = new Dictionary<string, string>() }, Item("high", "High")]), ETag(kept.Value.Version), Ct);
        Assert.Null(cleared.Value!.List.Values[0].Translations);
    }

    [Fact]
    public async Task Value_translations_need_a_language_the_app_has_and_text_that_fits()
    {
        var unknown = await Lists.CreateAsync(new CreateValueListRequest("a_list", "A", null, [Item("low") with { Translations = Texts("nl", "Laag") }]), Ct);
        var tooLong = await Lists.CreateAsync(new CreateValueListRequest("a_list", "A", null, [Item("low") with { Translations = Texts("de", new string('x', 101)) }]), Ct);

        Assert.Equal(["items[0].translations"], unknown.Error!.Errors.Keys);
        Assert.Equal(["items[0].translations"], tooLong.Error!.Errors.Keys);
    }

    [Fact]
    public async Task Field_translations_are_kept_until_something_else_is_sent()
    {
        var german = new FieldTranslation(" Größe ", " ", new Dictionary<string, string> { ["s"] = "klein", ["m"] = "" });
        var added = await Metadata.AddFieldAsync(
            CoreTypes.Incident,
            new AddFieldRequest("size", "Size", FieldType.Choice, Options: ["s", "m"], Translations: new Dictionary<string, FieldTranslation> { ["de"] = german, ["fr"] = new() }),
            Ct);

        var field = added.Value!.Fields.Single(f => f.Key == "size");
        Assert.Equal(["de"], field.Translations!.Keys);
        Assert.Equal(("Größe", null), (field.Translations["de"].Label, field.Translations["de"].Description));
        Assert.Equal(Texts("s", "klein"), field.Translations["de"].Options);
        Assert.Equal(Texts("de", "klein"), field.Choices[0].Translations);
        Assert.Null(field.Choices[1].Translations);

        var update = new UpdateFieldRequest("Size", Options: ["s", "m"]);
        Assert.True((await Metadata.UpdateFieldAsync(CoreTypes.Incident, "size", update, ETag((await ReadSizeAsync()).Version), Ct)).IsSuccess);
        Assert.Equal("Größe", (await ReadSizeAsync()).Field.Translations!["de"].Label);

        var clear = update with { Translations = new Dictionary<string, FieldTranslation>() };
        Assert.True((await Metadata.UpdateFieldAsync(CoreTypes.Incident, "size", clear, ETag((await ReadSizeAsync()).Version), Ct)).IsSuccess);
        Assert.Null((await ReadSizeAsync()).Field.Translations);
    }

    [Fact]
    public async Task Field_translations_are_checked_where_they_are_wrong()
    {
        async Task<IEnumerable<string>> ErrorsAsync(string language, FieldTranslation texts) => (await Metadata.AddFieldAsync(
            CoreTypes.Incident,
            new AddFieldRequest("size", "Size", FieldType.Choice, Options: ["s"], Translations: new Dictionary<string, FieldTranslation> { [language] = texts }),
            Ct)).Error!.Errors.Keys;

        Assert.Equal(["translations"], await ErrorsAsync("nl", new("Maat")));
        Assert.Equal(["translations.de.label"], await ErrorsAsync("de", new(new string('x', 101))));
        Assert.Equal(["translations.de.description"], await ErrorsAsync("de", new(Description: new string('x', 1001))));
        Assert.Equal(["translations.de.options"], await ErrorsAsync("de", new(Options: Texts("xl", "sehr groß"))));
    }
}
