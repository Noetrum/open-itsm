using System.Text.Json;
using System.Text.Json.Nodes;
using Noetrum.Testing;

namespace Noetrum.Host.Tests;

/// <summary>
/// The public contract is the committed <c>api/openapi.v1.json</c>. Any change to the generated
/// document fails here until the snapshot is regenerated (<c>UPDATE_SNAPSHOTS=1 dotnet test</c>) and
/// the diff reviewed; CI additionally checks the diff for breaking changes.
/// </summary>
public sealed class OpenApiSnapshotTests : IDisposable
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, IndentSize = 2 };

    private readonly NoetrumFactory _factory = new NoetrumFactory().WithSetting("ApiDocs:Enabled", "true");

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Generated_document_matches_the_committed_snapshot()
    {
        using var client = _factory.CreateClient();
        var json = await client.GetStringAsync("/openapi/v1.json", TestContext.Current.CancellationToken);
        var actual = Normalize(json);
        var directory = Path.Combine(RepositoryPaths.Root, "api");
        var path = Path.Combine(directory, "openapi.v1.json");

        if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1")
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(path, actual, TestContext.Current.CancellationToken);
            return;
        }

        Assert.True(File.Exists(path), $"Missing {path}. Run UPDATE_SNAPSHOTS=1 dotnet test --project tests/Noetrum.Host.Tests to create it.");
        var expected = (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
        if (expected != actual)
        {
            Assert.Fail($"The OpenAPI document changed (first difference: {FirstDifference(expected, actual)}). " +
                        "If intended, run UPDATE_SNAPSHOTS=1 dotnet test --project tests/Noetrum.Host.Tests and commit api/openapi.v1.json.");
        }
    }

    [Fact]
    public async Task Shared_enums_stay_non_nullable_when_some_uses_are_nullable()
    {
        using var client = _factory.CreateClient();
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", TestContext.Current.CancellationToken))!;
        var schemas = document["components"]!["schemas"]!;

        // ListValueDto.stateCategory is nullable; WorkItemDto.stateCategory is not. Both use the StateCategory schema.
        Assert.DoesNotContain(null, schemas["StateCategory"]!["enum"]!.AsArray());
        Assert.Contains(schemas["ListValueDto"]!["properties"]!["stateCategory"]!["oneOf"]!.AsArray(), s => s!["type"]?.GetValue<string>() == "null");
        Assert.Equal("#/components/schemas/StateCategory", schemas["WorkItemDto"]!["properties"]!["stateCategory"]!["$ref"]!.GetValue<string>());
    }

    [Fact]
    public async Task Posts_document_the_idempotency_key_header()
    {
        using var client = _factory.CreateClient();
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", TestContext.Current.CancellationToken))!;

        var posts = document["paths"]!.AsObject()
            .Select(path => path.Value!["post"])
            .OfType<JsonNode>()
            .ToList();

        Assert.NotEmpty(posts);
        Assert.All(posts, post => Assert.Contains(
            post["parameters"]!.AsArray(),
            p => p!["name"]!.GetValue<string>() == "Idempotency-Key" && p["in"]!.GetValue<string>() == "header"));
    }

    [Fact]
    public async Task Every_operation_documents_its_success_body_and_problem_responses()
    {
        using var client = _factory.CreateClient();
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", TestContext.Current.CancellationToken))!;

        var operations = document["paths"]!.AsObject()
            .SelectMany(path => path.Value!.AsObject().Select(op => (Name: $"{op.Key.ToUpperInvariant()} {path.Key}", Responses: op.Value!["responses"]!.AsObject())))
            .ToList();

        Assert.NotEmpty(operations);
        Assert.All(operations, op =>
        {
            var success = op.Responses.Where(r => r.Key.StartsWith('2')).ToList();
            Assert.True(success.Count > 0, $"{op.Name} documents no success response.");
            Assert.All(success.Where(r => r.Key != "204"), r => Assert.True(r.Value!["content"] is not null, $"{op.Name} {r.Key} has no response schema."));
            Assert.True(op.Responses["default"]?["content"]?["application/problem+json"] is not null, $"{op.Name} doesn't document problem details.");
        });
    }

    /// <summary>Drops the per-run server URL and fixes formatting so the snapshot is stable across machines.</summary>
    private static string Normalize(string json)
    {
        var document = JsonNode.Parse(json)!.AsObject();
        document.Remove("servers");
        return document.ToJsonString(Indented).ReplaceLineEndings("\n") + "\n";
    }

    private static string FirstDifference(string expected, string actual)
    {
        var expectedLines = expected.Split('\n');
        var actualLines = actual.Split('\n');
        for (var i = 0; i < Math.Max(expectedLines.Length, actualLines.Length); i++)
        {
            var e = i < expectedLines.Length ? expectedLines[i] : "<end>";
            var a = i < actualLines.Length ? actualLines[i] : "<end>";
            if (e != a)
            {
                return $"line {i + 1}: expected '{e.Trim()}' but was '{a.Trim()}'";
            }
        }

        return "none";
    }
}
