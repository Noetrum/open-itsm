using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Persistence.Outbox;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Reminders that certificates, warranties and support run out: who gets them, when, and only once each.</summary>
[Collection(OutboxTestGroup.Name)]
public sealed class ExpiryRemindersTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Items = "/api/v1/cmdb/items";
    private const string PeriodSetting = "/api/v1/settings/cmdb.expiry_reminder_days";
    private static readonly DateOnly Today = new(2027, 3, 1);
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(Today, new TimeOnly(8, 0), TimeSpan.Zero));

    public ExpiryRemindersTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString)
            .WithSetting("Cmdb:RunExpiryReminders", "false")
            .WithServices(services => services.AddSingleton<TimeProvider>(_time));
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Manager => new(_http!, "expiry-manager", "itsm-cmdb-managers");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient Person(string? groups = null) => new(_http!, $"expiry-{Guid.NewGuid():N}"[..20], groups);

    private static string In(int days) => Today.AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private async Task<ConfigurationItemDto> CreateAsync(string typeKey, string name, JsonObject ext, Guid? ownerGroupId = null)
    {
        var response = await Manager.PostAsync(Items, new { typeKey, name, ext, ownerGroupId });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<ConfigurationItemDto>(ApiClient.Json, Ct))!;
    }

    private async Task RemindAsync()
    {
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ExpiryReminderRunner>().RunAsync(Ct);
        }

        var dispatcher = _factory.Services.GetRequiredService<OutboxDispatcher>();
        for (var i = 0; await dispatcher.DispatchBatchAsync(Ct) > 0; i++)
        {
            Assert.True(i < 50, "The outbox never drained.");
        }
    }

    private static async Task<List<NotificationDto>> InboxAsync(ApiClient who) =>
        [.. (await who.GetJsonAsync<NotificationPage>("/api/v1/me/notifications")).Items.Where(n => n.Kind == NotificationKind.ItemsExpiring)];

    [Fact]
    public async Task The_technical_owner_is_reminded_once_per_stage_and_again_after_a_renewal()
    {
        _postgres.SkipIfUnavailable();
        var owner = Person();
        var name = $"www-{Guid.NewGuid():N}"[..16];
        var item = await CreateAsync("certificate", name, new JsonObject { ["technical_owner"] = await owner.PersonIdAsync(), ["expires_on"] = In(31) });

        await RemindAsync();
        Assert.Empty(await InboxAsync(owner));

        _time.Advance(TimeSpan.FromDays(1));
        await RemindAsync();
        await RemindAsync();
        var first = Assert.Single(await InboxAsync(owner));
        Assert.Equal(($"{name} expires on 1 Apr 2027", item.Id, Guid.Empty, string.Empty), (first.Summary, first.ConfigurationItemId, first.WorkItemId, first.WorkItemNumber));

        // Days 8 (nothing), 7 (a week left), 6 (nothing), then once after it passed.
        foreach (var (advance, expected) in new[] { (22, 1), (1, 2), (1, 2), (7, 3), (1, 3) })
        {
            _time.Advance(TimeSpan.FromDays(advance));
            await RemindAsync();
            var inbox = await InboxAsync(owner);
            Assert.True(inbox.Count == expected, $"{_time.GetUtcNow():O}: expected {expected}, got {string.Join(" | ", inbox.Select(n => $"{n.CreatedAt:O} {n.Summary}"))}");
        }

        Assert.Equal($"{name} expired on 1 Apr 2027", (await InboxAsync(owner))[0].Summary);

        var current = await Manager.GetAsync($"{Items}/{item.Id}");
        var renewed = item.Ext.DeepClone().AsObject();
        renewed["expires_on"] = In(60);
        Assert.Equal(HttpStatusCode.OK, (await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Items}/{item.Id}", new { name, status = "Active", ext = renewed }, current.Headers.ETag!.ToString())).StatusCode);
        await RemindAsync();
        Assert.Equal(4, (await InboxAsync(owner)).Count);
    }

    [Fact]
    public async Task A_group_gets_one_reminder_for_everything_without_an_owner()
    {
        _postgres.SkipIfUnavailable();
        var key = $"exp-{Guid.NewGuid():N}"[..16];
        var created = await Root.PostAsync("/api/v1/groups", new { key, name = "Hardware", externalId = $"idp-{key}" });
        var groupId = (await created.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<Guid>();
        var member = Person($"idp-{key}");
        await member.PersonIdAsync();
        await CreateAsync("computer", "laptop-a", new JsonObject { ["warranty_expires_on"] = In(20) }, groupId);
        await CreateAsync("server", "server-b", new JsonObject { ["support_ends_on"] = In(-2), ["warranty_expires_on"] = In(200) }, groupId);
        await CreateAsync("computer", "laptop-old", new JsonObject { ["warranty_expires_on"] = In(-400) }, groupId);
        await CreateAsync("computer", "laptop-nobody", new JsonObject { ["warranty_expires_on"] = In(20) });

        await RemindAsync();

        var reminder = Assert.Single(await InboxAsync(member));
        Assert.Null(reminder.ConfigurationItemId);
        Assert.StartsWith("2 expiry dates", reminder.Summary, StringComparison.Ordinal);
        Assert.Equal("server-b support ended on 27 Feb 2027; laptop-a warranty ends on 21 Mar 2027", reminder.Excerpt);
    }

    [Fact]
    public async Task The_list_filter_and_reminders_follow_the_setting_and_skip_retired_items()
    {
        _postgres.SkipIfUnavailable();
        var owner = Person();
        var ownerId = await owner.PersonIdAsync();
        var tag = $"flt{Guid.NewGuid():N}"[..12];
        JsonObject Ext(int days) => new() { ["technical_owner"] = ownerId, ["expires_on"] = In(days) };
        await CreateAsync("certificate", $"{tag} soon", Ext(10));
        await CreateAsync("certificate", $"{tag} later", Ext(50));
        var retired = await CreateAsync("certificate", $"{tag} retired", Ext(10));
        var current = await Manager.GetAsync($"{Items}/{retired.Id}");
        Assert.Equal(HttpStatusCode.OK, (await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Items}/{retired.Id}", new { name = retired.Name, status = "Retired", ext = retired.Ext }, current.Headers.ETag!.ToString())).StatusCode);

        async Task<IEnumerable<string>> ExpiringAsync() =>
            (await Manager.GetJsonAsync<ConfigurationItemPage>($"{Items}?q={tag}&expiring=true")).Items.Select(i => i.Name).Order(StringComparer.Ordinal);
        async Task SetPeriodAsync(int value)
        {
            var etag = (await Root.GetAsync(PeriodSetting)).Headers.ETag!.ToString();
            Assert.Equal(HttpStatusCode.OK, (await Root.SendIfMatchAsync(HttpMethod.Put, PeriodSetting, new { value }, etag)).StatusCode);
        }

        Assert.Equal([$"{tag} soon"], await ExpiringAsync());
        await SetPeriodAsync(0);
        await RemindAsync();
        Assert.Empty(await InboxAsync(owner));
        Assert.Equal([$"{tag} soon"], await ExpiringAsync());

        await SetPeriodAsync(60);
        Assert.Equal([$"{tag} later", $"{tag} soon"], await ExpiringAsync());
        await RemindAsync();
        Assert.StartsWith("2 expiry dates", Assert.Single(await InboxAsync(owner)).Summary, StringComparison.Ordinal);
        await SetPeriodAsync(30);
    }

    [Theory]
    [InlineData(31, 30, null)]
    [InlineData(30, 30, ExpiryStage.Upcoming)]
    [InlineData(8, 30, ExpiryStage.Upcoming)]
    [InlineData(7, 30, ExpiryStage.Imminent)]
    [InlineData(0, 30, ExpiryStage.Imminent)]
    [InlineData(-1, 30, ExpiryStage.Passed)]
    [InlineData(-7, 30, ExpiryStage.Passed)]
    [InlineData(-8, 30, null)]
    [InlineData(5, 3, null)]
    [InlineData(3, 3, ExpiryStage.Imminent)]
    public void Dates_call_for_a_reminder_by_how_far_off_they_are(int daysAway, int period, ExpiryStage? expected) =>
        Assert.Equal(expected, CiExpiry.StageOf(Today.AddDays(daysAway), Today, period));
}
