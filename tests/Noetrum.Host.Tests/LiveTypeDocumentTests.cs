using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Host.Tests;

/// <summary>The live type document must be a valid OpenAPI document, so client generators accept it.</summary>
public sealed class LiveTypeDocumentTests
{
    private static readonly string[] Choices = ["low", "high"];

    [Fact]
    public async Task The_live_document_is_valid_openapi()
    {
        var document = new TypeApiDocument(new Catalog(), new Schemas(), NullLogger<TypeApiDocument>.Instance);
        var json = (await document.BuildAsync(TestContext.Current.CancellationToken)).ToJsonString();

        var result = Microsoft.OpenApi.OpenApiDocument.Parse(json, "json");

        Assert.NotNull(result.Document);
        Assert.Empty(result.Diagnostic?.Errors ?? []);
        Assert.Contains("/api/v1/types/hardware_request/items/external/{externalId}", result.Document.Paths.Keys);
        Assert.True(result.Document.Components?.Schemas?.ContainsKey("HardwareRequestExt"));
    }

    private sealed class Catalog : ITypeCatalog
    {
        public Task<IReadOnlyList<TypeSchemaInfo>> ListTypesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TypeSchemaInfo>>(
        [
            new("work_item", "Work Item", BaseFamily.WorkItem, true, ["work_item"], "work_item"),
            new("hardware_request", "Hardware request", BaseFamily.WorkItem, false, ["work_item", "service_request", "hardware_request"], "service_request"),
        ]);

        public Task<IReadOnlyList<FieldSchemaInfo>?> GetFieldsAsync(string typeKey, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<FieldSchemaInfo>?>(
        [
            new("urgency", "Urgency", "How soon it's needed.", "Choice", "hardware_request", IsRequired: true, RequiredWhen: false, null, Choices, null),
            new("needed_by", "Needed by", null, "Date", "hardware_request", IsRequired: false, RequiredWhen: true, null, [], null),
            new("asset", "Asset", null, "Reference", "hardware_request", IsRequired: false, RequiredWhen: false, null, [], "computer"),
        ]);

        public Task<IReadOnlyList<string>?> GetCoreChoicesAsync(string typeKey, string path, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>?>(null);
    }

    private sealed class Schemas : ITypeSchemaService
    {
        public Task<TypeSchemaInfo?> GetTypeAsync(string typeKey, CancellationToken cancellationToken) => Task.FromResult<TypeSchemaInfo?>(null);

        public Task<PreparedRecord> PrepareAsync(string typeKey, JsonObject record, JsonObject? previous, CancellationToken cancellationToken) =>
            Task.FromResult(new PreparedRecord(record, [], []));

        public Task<LifecycleInfo?> GetLifecycleAsync(string typeKey, CancellationToken cancellationToken) => Task.FromResult<LifecycleInfo?>(new LifecycleInfo(
            "new",
            [new("new", "New", StateCategory.New, true), new("done", "Done", StateCategory.Closed, true)],
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["new"] = ["done"], ["done"] = [] }));
    }
}
