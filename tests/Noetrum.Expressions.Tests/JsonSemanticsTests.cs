using System.Text.Json.Nodes;

namespace Noetrum.Expressions.Tests;

public sealed class JsonSemanticsTests
{
    [Theory]
    [InlineData("1", "1.0", true)]
    [InlineData("1", "2", false)]
    [InlineData("1", "\"1\"", false)]
    [InlineData("{\"a\":1,\"b\":[1,2]}", "{\"b\":[1,2],\"a\":1}", true)]
    [InlineData("[1,2]", "[2,1]", false)]
    [InlineData("null", "null", true)]
    [InlineData("null", "0", false)]
    public void DeepEquals_compares_structurally(string a, string b, bool expected)
    {
        Assert.Equal(expected, JsonSemantics.DeepEquals(JsonNode.Parse(a), JsonNode.Parse(b)));
    }

    [Theory]
    [InlineData("[1,2]", "\"1,2\"", true)]
    [InlineData("true", "\"1\"", true)]
    [InlineData("null", "0", false)]
    public void LooseEquals_follows_javascript(string a, string b, bool expected)
    {
        Assert.Equal(expected, JsonSemantics.LooseEquals(JsonNode.Parse(a), JsonNode.Parse(b)));
    }

    [Fact]
    public void Numbers_created_from_clr_values_are_readable()
    {
        Assert.Equal(5d, JsonSemantics.ToNumber(JsonValue.Create(5)));
        Assert.Equal(5d, JsonSemantics.ToNumber(JsonValue.Create(5L)));
        Assert.Equal(2.5d, JsonSemantics.ToNumber(JsonValue.Create(2.5m)));
        Assert.True(JsonSemantics.DeepEquals(JsonValue.Create(1), JsonNode.Parse("1.0")));
        Assert.Equal("7", JsonSemantics.ToText(JsonValue.Create((short)7)));
    }

    [Fact]
    public void FromNumber_maps_non_finite_to_null()
    {
        Assert.Null(JsonSemantics.FromNumber(double.NaN));
        Assert.Null(JsonSemantics.FromNumber(double.PositiveInfinity));
    }
}
