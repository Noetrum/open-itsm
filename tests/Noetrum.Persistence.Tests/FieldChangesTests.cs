using System.Text.Json.Nodes;
using Noetrum.Persistence.BulkRuns;

namespace Noetrum.Persistence.Tests;

public sealed class FieldChangesTests
{
    private static readonly string[] Fields = ["title", "priority", "assignmentGroupId", "assigneeId", "ext"];
    private static readonly string[] Pair = ["assignmentGroupId", "assigneeId"];

    private static JsonObject Json(string json) => JsonNode.Parse(json)!.AsObject();

    private static void AssertJson(string expected, JsonObject actual) =>
        Assert.True(JsonNode.DeepEquals(Json(expected), actual), $"Expected {expected}, got {actual.ToJsonString()}");

    [Fact]
    public void Keeps_only_what_changed_extension_fields_one_by_one()
    {
        var change = FieldChanges.Between(
            Json("""{"typeKey":"a","title":"t","priority":3,"ext":{"rack":"A1","slot":3,"old":true}}"""),
            new JsonObject { ["typeKey"] = "b", ["title"] = "t", ["priority"] = 1, ["ext"] = new JsonObject { ["rack"] = "B2", ["slot"] = 3, ["new"] = "x" } }, Fields, Pair);

        Assert.NotNull(change);
        AssertJson("""{"priority":3,"ext.rack":"A1","ext.old":true,"ext.new":null}""", change.Value.Before);
        AssertJson("""{"priority":1,"ext.rack":"B2","ext.old":null,"ext.new":"x"}""", change.Value.After);
    }

    [Fact]
    public void Nothing_changed_when_only_other_fields_did() =>
        Assert.Null(FieldChanges.Between(Json("""{"stateCategory":"New","priority":3}"""), Json("""{"stateCategory":"Closed","priority":3}"""), Fields, Pair));

    [Fact]
    public void Keeps_both_of_a_pair_when_one_changed()
    {
        var change = FieldChanges.Between(Json("""{"assignmentGroupId":"g1","assigneeId":"p"}"""), Json("""{"assignmentGroupId":"g2","assigneeId":"p"}"""), Fields, Pair);
        AssertJson("""{"assignmentGroupId":"g1","assigneeId":"p"}""", change!.Value.Before);
    }

    [Fact]
    public void Puts_back_what_is_as_the_run_left_it_and_leaves_the_rest()
    {
        var undo = FieldChanges.Undo(
            Json("""{"title":"old","priority":3,"ext.rack":"A1","ext.new":null,"ext.rack_unit":4}"""),
            Json("""{"title":"new","priority":1,"ext.rack":"B2","ext.new":"x","ext.rack_unit":5}"""),
            Json("""{"title":"old","priority":2,"ext":{"rack":"B2","new":"x","rack_unit":6,"other":1}}"""), Pair);

        AssertJson("""{"ext":{"rack":"A1","new":null}}""", undo.Patch);
        Assert.Equal(["priority", "ext.rack_unit"], undo.ChangedSince);
        Assert.Equal("Changed again since, so left as it is: priority, rack unit.", undo.Note);
    }

    [Theory]
    [InlineData("""{"assignmentGroupId":"g2","assigneeId":null}""", """{"assignmentGroupId":"g1","assigneeId":"p"}""", 0)]
    [InlineData("""{"assignmentGroupId":"g2","assigneeId":"q"}""", "{}", 1)]
    [InlineData("""{"assignmentGroupId":"g1","assigneeId":"p"}""", "{}", 0)]
    public void A_pair_is_put_back_together_or_not_at_all(string current, string patch, int changedSince)
    {
        var undo = FieldChanges.Undo(
            Json("""{"assignmentGroupId":"g1","assigneeId":"p"}"""), Json("""{"assignmentGroupId":"g2","assigneeId":null}"""), Json(current), Pair);
        AssertJson(patch, undo.Patch);
        Assert.Equal(changedSince, undo.ChangedSince.Count);
    }

    [Theory]
    [InlineData("assignmentGroupId", "assignment group")]
    [InlineData("ext.rack_unit", "rack unit")]
    [InlineData("plannedStartAt", "planned start at")]
    public void Names_fields_in_words(string path, string words) => Assert.Equal(words, FieldChanges.Words(path));
}
