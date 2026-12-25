using System.Text.Json.Nodes;
using Noetrum.Persistence.Auditing;

namespace Noetrum.Persistence.Tests;

public sealed class JsonDiffTests
{
    [Fact]
    public void Nested_objects_diff_to_leaf_paths()
    {
        var before = JsonNode.Parse("""{"a": 1, "loc": {"site": "HQ", "floor": 2}, "tags": ["x"]}""");
        var after = JsonNode.Parse("""{"a": 1.0, "loc": {"site": "DC", "floor": 2}, "tags": ["x", "y"], "new": true}""");

        var changes = JsonDiff.Diff("ext", before, after);

        Assert.Equal(["ext.loc.site", "ext.new", "ext.tags"], changes.Select(c => c.Path));
    }

    [Fact]
    public void Scalar_to_object_is_a_single_change()
    {
        var changes = JsonDiff.Diff("v", JsonValue.Create(1), JsonNode.Parse("""{"x": 1}"""));

        Assert.Equal(["v"], changes.Select(c => c.Path));
    }

    [Fact]
    public void Created_or_removed_objects_expand_to_keys()
    {
        var created = JsonDiff.Diff("ext", null, JsonNode.Parse("""{"a": 1, "b": {"c": 2}}"""));
        var removed = JsonDiff.Diff("ext", JsonNode.Parse("""{"a": 1}"""), null);

        Assert.Equal(["ext.a", "ext.b.c"], created.Select(c => c.Path));
        Assert.Equal(["ext.a"], removed.Select(c => c.Path));
        Assert.Null(removed[0].New);
    }

    [Fact]
    public void Identical_values_produce_no_changes()
    {
        Assert.Empty(JsonDiff.Diff("ext", JsonNode.Parse("""{"a": [1, {"b": 2}]}"""), JsonNode.Parse("""{"a": [1, {"b": 2}]}""")));
    }
}
