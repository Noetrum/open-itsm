using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Collector.Tests;

public sealed class CollectorOptionsTests
{
    private readonly Dictionary<string, string?> _settings = new()
    {
        ["Noetrum:Url"] = "https://itsm.example.com",
        ["Noetrum:ApiKey"] = "nk_x",
        ["Scan:Targets:0"] = "10.0.0.0/24",
        ["Snmp:Credentials:0:Name"] = "switches",
        ["Snmp:Credentials:0:UserName"] = "noetrum",
        ["Snmp:Credentials:0:AuthenticationPassword"] = "12345678",
        ["Snmp:Credentials:0:EncryptionPassword"] = "87654321",
        ["Ssh:Credentials:0:Name"] = "linux",
        ["Ssh:Credentials:0:UserName"] = "noetrum",
        ["Ssh:Credentials:0:PrivateKeyFile"] = "/run/secrets/key",
        ["WinRm:Credentials:0:Name"] = "windows",
        ["WinRm:Credentials:0:UserName"] = "svc@EXAMPLE.COM",
        ["WinRm:Credentials:0:Password"] = "secret",
    };

    [Fact]
    public async Task Every_service_can_be_built()
    {
        await using var services = Build();
        services.GetRequiredService<IStartupValidator>().Validate();
        await using var scope = services.CreateAsyncScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<CollectorSync>());
        Assert.Equal(3, scope.ServiceProvider.GetServices<IDeviceProbe>().Count());
        Assert.Single(services.GetServices<IHostedService>());
    }

    [Theory]
    [InlineData("Noetrum:Url", "http://api:8080")]
    [InlineData("Scan:Targets:0", "10.0.0.0/8")]
    [InlineData("Scan:Targets:0", "10.0.0.5/24")]
    [InlineData("Scan:Targets:0", "::/0")]
    [InlineData("Scan:Exclude:0", "printer")]
    [InlineData("Scan:Interval", "00:01:00")]
    [InlineData("Scan:MissingAfter", "00:10:00")]
    [InlineData("Scan:MaxMissingPercent", "101")]
    [InlineData("Snmp:Credentials:0:EncryptionPassword", "")]
    [InlineData("Snmp:Credentials:0:AuthenticationPassword", "short")]
    [InlineData("Snmp:Credentials:0:Version", "V2c")]
    [InlineData("Ssh:Credentials:0:Password", "both")]
    [InlineData("Ssh:Credentials:0:Targets:0", "10.0.0")]
    [InlineData("Ssh:Credentials:0:Name", "")]
    [InlineData("WinRm:Credentials:0:Password", "")]
    public async Task Wrong_settings_stop_it_from_starting(string key, string value)
    {
        _settings[key] = value;
        await using var services = Build();
        Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate());
    }

    private ServiceProvider Build() => new ServiceCollection()
        .AddLogging()
        .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(_settings).Build())
        .AddCollector()
        .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
}
