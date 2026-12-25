using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Validation;

namespace Noetrum.Modules.Metadata.Tests;

public sealed class MetadataServiceTests : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private readonly AsyncServiceScope _scope;

    public MetadataServiceTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero)))
            .AddDbContext<MetadataDbContext>(o => o.UseInMemoryDatabase(database))
            .AddSingleton(JsonLogicEvaluator.CreateDefault())
            .AddSingleton<RecordValidator>()
            .AddSingleton<TypeRegistry>()
            .AddScoped<MetadataService>()
            .BuildServiceProvider();
        _scope = _services.CreateAsyncScope();
    }

    private MetadataService Service => _scope.ServiceProvider.GetRequiredService<MetadataService>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonObject Json(string json) => JsonNode.Parse(json)!.AsObject();

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _services.DisposeAsync();
    }

    private async Task CreateSecurityIncidentAsync()
    {
        var result = await Service.CreateTypeAsync(new CreateTypeRequest("security_incident", "Security Incident", CoreTypes.Incident), Ct);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Created_type_inherits_family_and_appears_in_listing()
    {
        var result = await Service.CreateTypeAsync(new CreateTypeRequest("laptop", "Laptop", CoreTypes.Computer), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(BaseFamily.ConfigurationItem, result.Value!.Family);
        Assert.Equal(["configuration_item", "computer", "laptop"], result.Value.Lineage);
        Assert.Contains(await Service.ListTypesAsync(Ct), t => t.Key == "laptop" && !t.IsCore);
    }

    [Theory]
    [InlineData("incident", "Dup", "work_item", MetadataErrorKind.Conflict)]
    [InlineData("new_type", "X", "no_such_parent", MetadataErrorKind.Validation)]
    [InlineData("Bad-Key", "X", "incident", MetadataErrorKind.Validation)]
    [InlineData("ok_key", "", "incident", MetadataErrorKind.Validation)]
    public async Task Invalid_type_requests_are_rejected(string key, string name, string parent, MetadataErrorKind expected)
    {
        var result = await Service.CreateTypeAsync(new CreateTypeRequest(key, name, parent), Ct);

        Assert.Equal(expected, result.Error?.Kind);
    }

    [Fact]
    public async Task Field_added_to_core_type_is_inherited_by_derived_types()
    {
        await CreateSecurityIncidentAsync();

        var added = await Service.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("severity", "Severity", FieldType.Choice, Options: ["sev1", "sev2"]), Ct);
        var derived = await Service.GetTypeAsync("security_incident", Ct);

        Assert.True(added.IsSuccess);
        Assert.Contains(derived!.Fields, f => f.Key == "severity" && f.DeclaredOn == CoreTypes.Incident);
    }

    [Fact]
    public async Task Field_key_must_be_unique_across_ancestors_and_descendants()
    {
        await CreateSecurityIncidentAsync();
        await Service.AddFieldAsync("security_incident", new AddFieldRequest("vector", "Attack vector", FieldType.Text), Ct);

        var onAncestor = await Service.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("vector", "Vector", FieldType.Text), Ct);
        await Service.AddFieldAsync(CoreTypes.WorkItem, new AddFieldRequest("cost_center", "Cost center", FieldType.Text), Ct);
        var onDescendant = await Service.AddFieldAsync("security_incident", new AddFieldRequest("cost_center", "CC", FieldType.Text), Ct);

        Assert.Equal(MetadataErrorKind.Conflict, onAncestor.Error?.Kind);
        Assert.Equal(MetadataErrorKind.Conflict, onDescendant.Error?.Kind);
    }

    [Theory]
    [MemberData(nameof(InvalidFields))]
    public async Task Invalid_field_requests_are_rejected(AddFieldRequest request, string errorField)
    {
        var result = await Service.AddFieldAsync(CoreTypes.Incident, request, Ct);

        Assert.Equal(MetadataErrorKind.Validation, result.Error?.Kind);
        Assert.Contains(errorField, result.Error!.Errors.Keys);
    }

    public static TheoryData<AddFieldRequest, string> InvalidFields() => new()
    {
        { new AddFieldRequest("sev", "Severity", FieldType.Choice), "options" },
        { new AddFieldRequest("sev", "Severity", FieldType.Choice, Options: ["a", "a"]), "options" },
        { new AddFieldRequest("name", "Name", FieldType.Text, Options: ["a"]), "options" },
        { new AddFieldRequest("ci", "CI", FieldType.Reference, ReferenceTypeKey: "nope"), "referenceTypeKey" },
        { new AddFieldRequest("count", "Count", FieldType.WholeNumber, MaxLength: 5), "maxLength" },
        { new AddFieldRequest("x", "X", FieldType.Text, RequiredWhen: Json("""{"eval": ["rm -rf"]}""")), "requiredWhen" },
        { new AddFieldRequest("x", "X", FieldType.Text, IsRequired: true, RequiredWhen: Json("""{"==": [1, 1]}""")), "requiredWhen" },
        { new AddFieldRequest("1x", "X", FieldType.Text), "key" },
    };

    [Fact]
    public async Task Field_on_unknown_type_is_not_found()
    {
        var result = await Service.AddFieldAsync("ghost", new AddFieldRequest("x", "X", FieldType.Text), Ct);

        Assert.Equal(MetadataErrorKind.NotFound, result.Error?.Kind);
    }

    [Fact]
    public async Task Derived_type_can_override_an_inherited_rule()
    {
        await CreateSecurityIncidentAsync();
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("priority_range", Json("""{"<=": [{"var": "priority"}, 4]}"""), "Priority 1-4"), Ct);

        var result = await Service.AddRuleAsync("security_incident", new AddRuleRequest("priority_range", Json("""{"<=": [{"var": "priority"}, 2]}"""), "Security incidents are P1-P2"), Ct);

        Assert.True(result.IsSuccess);
        var rule = Assert.Single(result.Value!.Rules);
        Assert.Equal("security_incident", rule.DeclaredOn);
        Assert.Equal("Security incidents are P1-P2", rule.Message);
    }

    [Fact]
    public async Task Derived_type_can_disable_an_inherited_rule_but_not_a_missing_one()
    {
        await CreateSecurityIncidentAsync();
        await Service.AddRuleAsync(CoreTypes.Incident, new AddRuleRequest("needs_ci", Json("""{"!!": {"var": "ci"}}"""), "Pick a CI"), Ct);

        var disabled = await Service.AddRuleAsync("security_incident", new AddRuleRequest("needs_ci", Json("""{"==": [1, 1]}"""), "n/a", IsDisabled: true), Ct);
        var bogus = await Service.AddRuleAsync("security_incident", new AddRuleRequest("never_existed", Json("""{"==": [1, 1]}"""), "n/a", IsDisabled: true), Ct);

        Assert.True(disabled.IsSuccess);
        Assert.Empty(disabled.Value!.Rules);
        Assert.Equal(MetadataErrorKind.Validation, bogus.Error?.Kind);
    }

    [Fact]
    public async Task Rule_validation()
    {
        await Service.AddRuleAsync(CoreTypes.Task, new AddRuleRequest("r1", Json("""{"==": [1, 1]}"""), "ok"), Ct);

        var duplicate = await Service.AddRuleAsync(CoreTypes.Task, new AddRuleRequest("r1", Json("""{"==": [1, 1]}"""), "again"), Ct);
        var unknownOp = await Service.AddRuleAsync(CoreTypes.Task, new AddRuleRequest("r2", Json("""{"exec": ["x"]}"""), "bad"), Ct);
        var unknownField = await Service.AddRuleAsync(CoreTypes.Task, new AddRuleRequest("r3", Json("""{"==": [1, 1]}"""), "bad", FieldKey: "nope"), Ct);

        Assert.Equal(MetadataErrorKind.Conflict, duplicate.Error?.Kind);
        Assert.Equal(MetadataErrorKind.Validation, unknownOp.Error?.Kind);
        Assert.Equal(MetadataErrorKind.Validation, unknownField.Error?.Kind);
    }

    [Fact]
    public async Task Validate_record_uses_current_metadata()
    {
        await Service.AddFieldAsync(CoreTypes.Incident, new AddFieldRequest("severity", "Severity", FieldType.Choice, IsRequired: true, Options: ["sev1"]), Ct);

        var result = await Service.ValidateRecordAsync(CoreTypes.Incident, new ValidateRecordRequest(Json("""{"ext": {}}""")), Ct);

        Assert.False(result.Value!.IsValid);
        Assert.Contains(result.Value.Errors, e => e.Path == "ext.severity" && e.Code == "required");
    }
}
