using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Jira.Tests;

public sealed class JiraConnectorOptionsTests
{
    private readonly Dictionary<string, string?> _settings = new()
    {
        ["Noetrum:Url"] = "https://itsm.example.com",
        ["Noetrum:ApiKey"] = "nk_x",
        ["Jira:Url"] = "https://example.atlassian.net",
        ["Jira:Email"] = "bot@example.com",
        ["Jira:ApiToken"] = "t",
        ["Jira:Destinations:0:Key"] = "network",
        ["Jira:Destinations:0:Name"] = "Network team",
        ["Jira:Destinations:0:Project"] = "NET",
        ["Jira:Destinations:1:Key"] = "apps",
        ["Jira:Destinations:1:Name"] = "Applications",
        ["Jira:Destinations:1:Project"] = "APP",
        ["Jira:Destinations:1:IssueType"] = "Bug",
        ["Jira:Destinations:1:Labels:0"] = "itsm",
    };

    private ServiceProvider Build() => new ServiceCollection()
        .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(_settings).Build())
        .AddLogging()
        .AddJiraConnector()
        .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

    [Fact]
    public async Task Every_service_can_be_built_and_destinations_are_read()
    {
        await using var services = Build();
        services.GetRequiredService<IStartupValidator>().Validate();
        Assert.NotNull(services.GetRequiredService<EscalationRelay>());
        Assert.Single(services.GetServices<IHostedService>());
        var destinations = services.GetRequiredService<IOptions<JiraOptions>>().Value.Destinations;
        Assert.Equal(["Task", "Bug"], destinations.Select(d => d.IssueType));
        Assert.Equal(["itsm"], destinations[1].Labels);
    }

    [Theory]
    [InlineData("Noetrum:ApiKey", "")]
    [InlineData("Jira:Url", null)]
    [InlineData("Jira:Url", "http://example.atlassian.net")]
    [InlineData("Jira:ApiUrl", "http://api.atlassian.com/ex/jira/x")]
    [InlineData("Jira:Email", "")]
    [InlineData("Jira:Email", "a:b")]
    [InlineData("Jira:ApiToken", " ")]
    [InlineData("Jira:PollInterval", "00:00:01")]
    [InlineData("Jira:StatusInterval", "00:00:10")]
    [InlineData("Jira:WebUrl", "itsm.example.com")]
    [InlineData("Jira:Destinations:0:Key", "net work")]
    [InlineData("Jira:Destinations:0:Key", "apps")]
    [InlineData("Jira:Destinations:0:Name", "")]
    [InlineData("Jira:Destinations:0:Project", "")]
    [InlineData("Jira:Destinations:1:IssueType", " ")]
    [InlineData("Jira:Destinations:1:Labels:0", "two words")]
    public async Task Wrong_settings_stop_it_from_starting(string key, string? value)
    {
        _settings[key] = value;
        await using var services = Build();
        Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate());
    }

    [Fact]
    public async Task It_needs_a_destination()
    {
        foreach (var key in _settings.Keys.Where(k => k.StartsWith("Jira:Destinations", StringComparison.Ordinal)).ToList())
        {
            _settings.Remove(key);
        }

        await using var services = Build();
        Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate());
    }

    [Theory]
    [InlineData(30, 1, null, 60)]
    [InlineData(30, 9, null, 900)]
    [InlineData(3600, 1, null, 3600)]
    [InlineData(30, 1, 600, 600)]
    [InlineData(30, 1, 5, 60)]
    [InlineData(30, 1, 999_999, 86_400)]
    public void Failures_are_followed_by_longer_waits(int interval, int failures, int? retryAfter, int expected) =>
        Assert.Equal(TimeSpan.FromSeconds(expected), JiraWorker.RetryDelay(TimeSpan.FromSeconds(interval), failures, retryAfter is { } seconds ? TimeSpan.FromSeconds(seconds) : null));
}
