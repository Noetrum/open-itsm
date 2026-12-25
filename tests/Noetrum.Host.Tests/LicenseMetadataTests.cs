using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace Noetrum.Host.Tests;

/// <summary>The project is GPL-3.0-only; every place that states a license must say exactly that.</summary>
public sealed class LicenseMetadataTests
{
    private const string Spdx = "GPL-3.0-only";

    [Fact]
    public void License_file_is_the_gplv3_text()
    {
        var text = File.ReadAllText(Path.Combine(RepositoryPaths.Root, "LICENSE"));
        Assert.Contains("GNU GENERAL PUBLIC LICENSE", text, StringComparison.Ordinal);
        Assert.Contains("Version 3, 29 June 2007", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Nuget_packages_declare_the_spdx_id()
    {
        var props = XDocument.Load(Path.Combine(RepositoryPaths.Root, "Directory.Build.props"));
        Assert.Equal(Spdx, props.Descendants("PackageLicenseExpression").Single().Value);
    }

    [Theory]
    [InlineData("web/package.json")]
    [InlineData("web/packages/expressions/package.json")]
    public void Npm_packages_declare_the_spdx_id(string relativePath)
    {
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, relativePath)));
        Assert.Equal(Spdx, (string?)json?["license"]);
    }

    // OpenApiSnapshotTests keeps the generated document identical to this snapshot.
    [Fact]
    public void Openapi_snapshot_declares_the_spdx_id()
    {
        var license = JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, "api", "openapi.v1.json")))?["info"]?["license"];
        Assert.Equal(Spdx, (string?)license?["identifier"]);
        Assert.Null(license?["url"]);
    }
}
