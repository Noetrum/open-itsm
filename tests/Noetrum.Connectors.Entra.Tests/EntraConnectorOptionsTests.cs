using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Noetrum.Connectors.Graph;

namespace Noetrum.Connectors.Entra.Tests;

public sealed class EntraConnectorOptionsTests
{
    [Theory]
    [InlineData("https://itsm.example.com", false, true)]
    [InlineData("http://localhost:5080", false, true)]
    [InlineData("http://api:8080", false, false)]
    [InlineData("http://api:8080", true, true)]
    [InlineData("ftp://api", true, false)]
    public void The_API_key_only_goes_unencrypted_when_allowed(string url, bool allowHttp, bool valid) =>
        Assert.Equal(valid, new NoetrumOptions { Url = new Uri(url), ApiKey = "nk_x", AllowInsecureHttp = allowHttp }.IsValid());

    [Fact]
    public void The_issuer_is_the_one_in_the_tenants_v2_tokens() =>
        Assert.Equal(
            "https://login.microsoftonline.com/aaaaaaaa-1111-1111-1111-111111111111/v2.0",
            new EntraOptions { TenantId = "AAAAAAAA-1111-1111-1111-111111111111" }.Issuer);

    [Fact]
    public async Task Every_service_can_be_built_and_settings_are_checked()
    {
        var settings = new Dictionary<string, string?>
        {
            ["Noetrum:Url"] = "https://itsm.example.com",
            ["Noetrum:ApiKey"] = "nk_x",
            ["Entra:TenantId"] = "11111111-1111-1111-1111-111111111111",
            ["Entra:ClientId"] = "app",
            ["Entra:ClientSecret"] = "secret",
        };
        await using (var services = Build(settings))
        {
            Assert.NotNull(services.GetRequiredService<DirectorySync>());
        }

        settings["Entra:TenantId"] = "contoso.onmicrosoft.com";
        await using var invalid = Build(settings);
        Assert.Throws<OptionsValidationException>(() => invalid.GetRequiredService<DirectorySync>());
    }

    private static ServiceProvider Build(Dictionary<string, string?> settings) => new ServiceCollection()
        .AddLogging()
        .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
        .AddEntraConnector()
        .BuildServiceProvider();
}
