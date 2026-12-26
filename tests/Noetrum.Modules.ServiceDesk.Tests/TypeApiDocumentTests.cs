using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Application;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class TypeApiDocumentTests
{
    private static readonly string[] Severities = ["sev1", "sev2"];

    private static FieldSchemaInfo Field(string key, string type, IReadOnlyList<string>? choices = null, int? maxLength = null, string declaredOn = "security_incident") =>
        new(key, key, null, type, declaredOn, IsRequired: false, RequiredWhen: false, maxLength, choices ?? [], ReferenceTypeKey: null);

    [Fact]
    public void Hand_written_item_schema_matches_the_dto() =>
        Assert.Equal(CamelCaseProperties(typeof(WorkItemDto)), TypeApiDocument.ItemProperties.Order(StringComparer.Ordinal));

    [Fact]
    public void Hand_written_create_schema_matches_the_request_without_the_type() =>
        Assert.Equal(CamelCaseProperties(typeof(CreateWorkItemRequest)).Where(p => p != "typeKey"), TypeApiDocument.CreateProperties.Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("Text", "string", null)]
    [InlineData("LongText", "string", null)]
    [InlineData("WholeNumber", "integer", null)]
    [InlineData("Number", "number", null)]
    [InlineData("Boolean", "boolean", null)]
    [InlineData("Date", "string", "date")]
    [InlineData("DateTime", "string", "date-time")]
    [InlineData("Person", "string", "uuid")]
    [InlineData("Group", "string", "uuid")]
    [InlineData("Reference", "string", "uuid")]
    [InlineData("MultiChoice", "array", null)]
    public void Field_types_map_to_json_schema(string fieldType, string jsonType, string? format)
    {
        var schema = TypeApiDocument.FieldSchema(Field("f", fieldType));
        Assert.Equal(jsonType, schema["type"]!.GetValue<string>());
        Assert.Equal(format, schema["format"]?.GetValue<string>());
    }

    [Fact]
    public void Choices_become_enums_and_unknown_types_accept_anything()
    {
        var choice = TypeApiDocument.FieldSchema(Field("severity", "Choice", Severities));
        Assert.Equal(Severities, choice["enum"]!.AsArray().Select(v => v!.GetValue<string>()));

        var multi = TypeApiDocument.FieldSchema(Field("tags", "MultiChoice", Severities));
        Assert.Equal(Severities, multi["items"]!["enum"]!.AsArray().Select(v => v!.GetValue<string>()));

        Assert.Equal(500, TypeApiDocument.FieldSchema(Field("note", "Text", maxLength: 500))["maxLength"]!.GetValue<int>());
        Assert.Empty(TypeApiDocument.FieldSchema(Field("future", "Hologram")));
    }

    [Theory]
    [InlineData("incident", "Incident")]
    [InlineData("security_incident", "SecurityIncident")]
    [InlineData("a-b.c", "ABC")]
    [InlineData("_9lives", "T9lives")]
    public void Type_keys_become_schema_names(string key, string expected) =>
        Assert.Equal(expected, TypeApiDocument.SchemaName(key));

    [Fact]
    public async Task Only_concrete_work_item_types_get_paths()
    {
        var catalog = new FakeCatalog(new Dictionary<string, IReadOnlyList<FieldSchemaInfo>>
        {
            ["security_incident"] = [Field("severity", "Choice", Severities), Field("impact", "Text", maxLength: 100, declaredOn: "incident")],
        });
        var document = await new TypeApiDocument(catalog, new FakeTypeSchemaService(), NullLogger<TypeApiDocument>.Instance).BuildAsync(TestContext.Current.CancellationToken);

        var paths = document["paths"]!.AsObject().Select(p => p.Key).ToList();
        Assert.Contains("/api/v1/types/incident/items", paths);
        Assert.Contains("/api/v1/types/security_incident/items/{id}", paths);
        Assert.DoesNotContain("/api/v1/types/work_item/items", paths);
        Assert.DoesNotContain("/api/v1/types/server/items", paths);

        var ext = document["components"]!["schemas"]!["SecurityIncidentExt"]!;
        Assert.Equal("Inherited from incident.", ext["properties"]!["impact"]!["description"]!.GetValue<string>());
        Assert.Equal("security_incident", document["components"]!["schemas"]!["SecurityIncident"]!["properties"]!["typeKey"]!["const"]!.GetValue<string>());
        Assert.Contains("on_hold", document["components"]!["schemas"]!["SecurityIncidentPatch"]!["properties"]!["status"]!["enum"]!.AsArray().Select(s => s!.GetValue<string>()));
    }

    private static List<string> CamelCaseProperties(Type type) =>
        [.. type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)).Order(StringComparer.Ordinal)];

    internal sealed class FakeCatalog(Dictionary<string, IReadOnlyList<FieldSchemaInfo>> fields) : ITypeCatalog
    {
        private static readonly TypeSchemaInfo[] Types =
        [
            new("work_item", "Work Item", BaseFamily.WorkItem, true, ["work_item"], "work_item"),
            new("incident", "Incident", BaseFamily.WorkItem, false, ["work_item", "incident"], "incident"),
            new("security_incident", "Security Incident", BaseFamily.WorkItem, false, ["work_item", "incident", "security_incident"], "incident"),
            new("server", "Server", BaseFamily.ConfigurationItem, false, ["configuration_item", "computer", "server"], "server"),
        ];

        public Task<IReadOnlyList<TypeSchemaInfo>> ListTypesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TypeSchemaInfo>>(Types);

        public Task<IReadOnlyList<FieldSchemaInfo>?> GetFieldsAsync(string typeKey, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FieldSchemaInfo>?>(fields.TryGetValue(typeKey, out var found) ? found : Types.Any(t => t.Key == typeKey) ? [] : null);

        public Task<IReadOnlyList<string>?> GetCoreChoicesAsync(string typeKey, string path, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>?>(null);
    }
}
