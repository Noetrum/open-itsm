using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class JsonMergePatchTests
{
    // Test cases from RFC 7396 Appendix A (object targets and patches only).
    [Theory]
    [InlineData("""{"a":"b"}""", """{"a":"c"}""", """{"a":"c"}""")]
    [InlineData("""{"a":"b"}""", """{"b":"c"}""", """{"a":"b","b":"c"}""")]
    [InlineData("""{"a":"b"}""", """{"a":null}""", """{}""")]
    [InlineData("""{"a":"b","b":"c"}""", """{"a":null}""", """{"b":"c"}""")]
    [InlineData("""{"a":["b"]}""", """{"a":"c"}""", """{"a":"c"}""")]
    [InlineData("""{"a":"c"}""", """{"a":["b"]}""", """{"a":["b"]}""")]
    [InlineData("""{"a":{"b":"c"}}""", """{"a":{"b":"d","c":null}}""", """{"a":{"b":"d"}}""")]
    [InlineData("""{"a":[{"b":"c"}]}""", """{"a":[1]}""", """{"a":[1]}""")]
    [InlineData("""{"e":null}""", """{"a":1}""", """{"e":null,"a":1}""")]
    [InlineData("""{}""", """{"a":{"bb":{"ccc":null}}}""", """{"a":{"bb":{}}}""")]
    public void Rfc7396_examples(string target, string patch, string expected)
    {
        var result = JsonMergePatch.Apply(Parse(target), Parse(patch));

        Assert.True(JsonNode.DeepEquals(Parse(expected), result), result.ToJsonString());
    }

    [Fact]
    public void Inputs_are_not_modified()
    {
        var target = Parse("""{"a":{"b":1}}""");
        var patch = Parse("""{"a":{"c":2}}""");

        JsonMergePatch.Apply(target, patch);

        Assert.Equal("""{"a":{"b":1}}""", target.ToJsonString());
        Assert.Equal("""{"a":{"c":2}}""", patch.ToJsonString());
    }

    private static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();
}
