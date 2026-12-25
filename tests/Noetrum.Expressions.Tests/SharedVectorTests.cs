using System.Text.Json.Nodes;

namespace Noetrum.Expressions.Tests;

/// <summary>
/// Runs the language-neutral vectors in <c>spec/expressions</c>. The TypeScript evaluator runs the
/// same files, which keeps client-side form rules and server-side enforcement in agreement.
/// </summary>
public sealed class SharedVectorTests
{
    private static readonly JsonLogicEvaluator Evaluator = JsonLogicEvaluator.CreateDefault();

    private static readonly Lazy<IReadOnlyDictionary<string, JsonObject>> Vectors = new(LoadVectors);

    public static TheoryData<string> VectorIds => [.. Vectors.Value.Keys];

    [Theory]
    [MemberData(nameof(VectorIds))]
    public void Vector_evaluates_to_expected(string id)
    {
        var vector = Vectors.Value[id];
        var context = new EvaluationContext(vector["data"], vector["previous"]);

        var actual = Evaluator.Evaluate(vector["rule"], context);

        Assert.True(
            JsonSemantics.DeepEquals(vector["expected"], actual),
            $"{id}: expected {vector["expected"]?.ToJsonString() ?? "null"} but got {actual?.ToJsonString() ?? "null"}");
    }

    private static Dictionary<string, JsonObject> LoadVectors()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "vectors");
        var vectors = new Dictionary<string, JsonObject>(StringComparer.Ordinal);

        foreach (var file in Directory.EnumerateFiles(directory, "*.json").Order(StringComparer.Ordinal))
        {
            var cases = JsonNode.Parse(File.ReadAllText(file))!.AsArray();
            foreach (var item in cases)
            {
                var vector = item!.AsObject();
                var id = $"{Path.GetFileNameWithoutExtension(file)}: {vector["description"]}";
                vectors.Add(id, vector);
            }
        }

        return vectors;
    }
}
