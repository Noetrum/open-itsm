using System.Text.Json.Nodes;

namespace Noetrum.Host.Tests;

/// <summary>
/// Outside development, console logs are JSON: values from requests and mail (subjects, alert fields, ids) can
/// hold line breaks, and the plain formatter would print them raw, letting a sender forge log lines.
/// </summary>
public sealed class LoggingConfigurationTests
{
    private static string FormatterIn(string file) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, "src", "Noetrum.Host", file)))!["Logging"]!["Console"]!["FormatterName"]!.GetValue<string>();

    [Fact]
    public void Production_console_logs_escape_control_characters() => Assert.Equal("json", FormatterIn("appsettings.json"));

    [Fact]
    public void Development_keeps_readable_logs() => Assert.Equal("simple", FormatterIn("appsettings.Development.json"));
}
