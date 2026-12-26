using System.Text.Json.Nodes;
using Noetrum.Modules.Cmdb.Application;

namespace Noetrum.IntegrationTests;

public sealed class IdentificationProbeTests
{
    private static readonly string[] SerialAndName = ["serial", "name"];

    private static CreateConfigurationItemRequest Request(string? name, string ext) =>
        new("laptop", name, null, null, null, JsonNode.Parse(ext)!.AsObject());

    [Theory]
    [InlineData("""{"serial": "SN1"}""", true)]
    [InlineData("""{"serial": 42}""", true)]
    [InlineData("""{"serial": true}""", true)]
    [InlineData("""{"serial": " "}""", false)]
    [InlineData("""{"serial": ""}""", false)]
    [InlineData("""{"serial": null}""", false)]
    [InlineData("""{"serial": ["SN1"]}""", false)]
    [InlineData("""{"serial": {"a": 1}}""", false)]
    [InlineData("""{}""", false)]
    public void Rules_only_apply_with_a_scalar_value_for_every_field(string ext, bool applies)
    {
        var probe = CmdbService.ProbeFor(SerialAndName, Request(" lap-1 ", ext));
        Assert.Equal(applies, probe is not null);
        if (probe is { } p)
        {
            Assert.Equal("lap-1", p.Name);
            Assert.Equal(JsonNode.Parse(ext)!["serial"]!.ToJsonString(), p.Ext["serial"]!.ToJsonString());
        }
    }

    [Fact]
    public void A_rule_on_the_name_needs_a_name()
    {
        Assert.Null(CmdbService.ProbeFor(SerialAndName, Request("  ", """{"serial": "SN1"}""")));
        Assert.Null(CmdbService.ProbeFor(SerialAndName, Request(null, """{"serial": "SN1"}""")));
    }
}
