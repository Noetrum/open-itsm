using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Intune.Tests;

public sealed class IntuneConnectorOptionsTests
{
    private readonly Dictionary<string, string?> _settings = new()
    {
        ["Noetrum:Url"] = "https://itsm.example.com",
        ["Noetrum:ApiKey"] = "nk_x",
        ["Entra:TenantId"] = "11111111-1111-1111-1111-111111111111",
        ["Entra:ClientId"] = "app",
        ["Entra:ClientSecret"] = "secret",
    };

    [Fact]
    public async Task Every_service_can_be_built()
    {
        await using var services = Build();
        Assert.NotNull(services.GetRequiredService<DeviceSync>());
        Assert.Single(services.GetServices<IHostedService>());
    }

    [Theory]
    [InlineData("Entra:TenantId", "contoso.onmicrosoft.com")]
    [InlineData("Noetrum:Url", "http://api:8080")]
    [InlineData("Intune:ComputerType", " ")]
    [InlineData("Sync:Interval", "00:01:00")]
    [InlineData("Sync:MissingDevices", "7")]
    [InlineData("Sync:MaxMissingPercent", "101")]
    public async Task Wrong_settings_stop_it_from_starting(string key, string value)
    {
        _settings[key] = value;
        await using var services = Build();
        Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate());
    }

    private ServiceProvider Build() => new ServiceCollection()
        .AddLogging()
        .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(_settings).Build())
        .AddIntuneConnector()
        .BuildServiceProvider();
}
