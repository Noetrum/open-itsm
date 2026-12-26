using System.Text.Json.Nodes;
using Noetrum.Modules.Cmdb.Application;

namespace Noetrum.IntegrationTests;

public sealed class IdentificationProbeTests
{
    private static readonly string[] SerialAndName = ["serial", "name"];

    private static readonly HashSet<string> NoText = new(StringComparer.Ordinal);

    private static readonly HashSet<string> SerialIsText = new(["serial"], StringComparer.Ordinal);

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
        var probe = CmdbService.ProbeFor(SerialAndName, Request(" lap-1 ", ext), NoText);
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
        Assert.Null(CmdbService.ProbeFor(SerialAndName, Request("  ", """{"serial": "SN1"}"""), NoText));
        Assert.Null(CmdbService.ProbeFor(SerialAndName, Request(null, """{"serial": "SN1"}"""), NoText));
    }

    [Fact]
    public void Text_fields_are_compared_trimmed_and_other_values_exactly()
    {
        var text = CmdbService.ProbeFor(SerialAndName, Request("Lap-1", """{"serial": "  SN1 "}"""), SerialIsText)!;
        Assert.Empty(text.Ext);
        Assert.Equal("SN1", text.Text["serial"]);

        // Only the whitespace the database trims from stored values: a no-break space is part of the value.
        Assert.Equal("SN1\u00A0", CmdbService.ProbeFor(SerialAndName, Request("Lap-1", """{"serial": " SN1\u00A0 "}"""), SerialIsText)!.Text["serial"]);

        // A number in a text field (left alone by the type's rules) still matches exactly.
        var number = CmdbService.ProbeFor(SerialAndName, Request("Lap-1", """{"serial": 42}"""), SerialIsText)!;
        Assert.Empty(number.Text);
        Assert.Equal("42", number.Ext["serial"]!.ToJsonString());
    }

    [Fact]
    public void Probe_sql_keeps_field_names_and_values_out_of_the_sql_text()
    {
        var hostile = new CmdbService.Probe(new JsonObject { ["a'--"] = 1 }, new Dictionary<string, string> { ["b'--"] = "c'--" }, "x'; DROP TABLE t; --");
        var (sql, parameters) = CmdbService.ProbeSql("laptop", hostile);
        Assert.DoesNotContain("'", sql, StringComparison.Ordinal);
        Assert.Contains("lower(btrim(i.ext ->> @f0, @ws)) = lower(@v0)", sql, StringComparison.Ordinal);
        Assert.Contains("lower(btrim(i.name, @ws)) = lower(@name)", sql, StringComparison.Ordinal);
        Assert.Equal(["type", "ws", "ext", "f0", "v0", "name"], parameters.Select(p => p.ParameterName));
    }
}
