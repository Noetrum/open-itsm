using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Service announcements: who writes them, and who sees which, when.</summary>
public sealed class AnnouncementTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Url = "/api/v1/announcements";
    private readonly PostgresFixture _postgres;
    private readonly HttpClient? _http;

    public AnnouncementTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _http = postgres.ConnectionString is null ? null : postgres.Host.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Requester => new(_http!, "news-requester");

    private ApiClient Agent => new(_http!, "news-agent", "itsm-agents");

    private ApiClient Manager => new(_http!, "news-manager", "itsm-desk-managers");

    private async Task<ManagedAnnouncementDto> AnnounceAsync(object announcement)
    {
        var response = await Manager.PostAsync(Url, announcement);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<ManagedAnnouncementDto>(ApiClient.Json, Ct))!;
    }

    private static async Task<List<Guid>> SeenByAsync(ApiClient person) => [.. (await person.GetJsonAsync<List<AnnouncementDto>>($"{Url}/current")).Select(a => a.Id)];

    [Fact]
    public async Task People_see_current_announcements_meant_for_them_outages_first()
    {
        _postgres.SkipIfUnavailable();
        var now = DateTimeOffset.UtcNow;
        var outage = await AnnounceAsync(new { kind = "Outage", audience = "Everyone", title = " Email is down ", body = "We're on it.", showFrom = now.AddHours(-2) });
        var news = await AnnounceAsync(new { kind = "Information", audience = "Everyone", title = "New coffee", showFrom = now.AddHours(-1), showUntil = now.AddDays(1) });
        var staff = await AnnounceAsync(new { kind = "Maintenance", audience = "Staff", title = "Failover test", showFrom = now.AddHours(-1) });
        var later = await AnnounceAsync(new { kind = "Maintenance", audience = "Everyone", title = "Next week", showFrom = now.AddDays(7) });
        var over = await AnnounceAsync(new { kind = "Outage", audience = "Everyone", title = "Fixed", showFrom = now.AddDays(-2), showUntil = now.AddDays(-1) });
        Assert.Equal("Email is down", outage.Title);

        Assert.Equal([outage.Id, news.Id], await SeenByAsync(Requester));
        Assert.Equal([outage.Id, staff.Id, news.Id], await SeenByAsync(Agent));
        Assert.Equal(new[] { outage, news, staff, later, over }.Select(a => a.Id).Order(), (await Manager.GetJsonAsync<List<ManagedAnnouncementDto>>(Url)).Select(a => a.Id).Order());

        // Ending it takes it off everyone's pages.
        var ended = await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Url}/{outage.Id}",
            new { kind = "Outage", audience = "Everyone", title = "Email is down", showFrom = now.AddHours(-2), showUntil = now.AddMinutes(-1) }, outage.Etag);
        Assert.Equal(HttpStatusCode.OK, ended.StatusCode);
        Assert.Equal([news.Id], await SeenByAsync(Requester));

        // The version it was loaded with is no longer the newest.
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Url}/{outage.Id}", null, outage.Etag)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Manager.DeleteAsync($"{Url}/{news.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Url}/{news.Id}", null, news.Etag)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Url}/{news.Id}", null, news.Etag)).StatusCode);
        Assert.Empty(await SeenByAsync(Requester));
    }

    [Fact]
    public async Task Only_managers_write_them_and_mistakes_are_explained()
    {
        _postgres.SkipIfUnavailable();
        var valid = new { kind = "Information", audience = "Everyone", title = "Hello" };
        foreach (var person in new[] { Requester, Agent })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await person.PostAsync(Url, valid)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await person.GetAsync(Url)).StatusCode);
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var (wrong, field) in new (object, string)[]
        {
            (new { kind = 9, audience = "Everyone", title = "Hello" }, "kind"),
            (new { kind = "Outage", audience = 9, title = "Hello" }, "audience"),
            (new { kind = "Outage", audience = "Everyone", title = " " }, "title"),
            (new { kind = "Outage", audience = "Everyone", title = "Two\nlines" }, "title"),
            (new { kind = "Outage", audience = "Everyone", title = "Hello", body = new string('x', 4_001) }, "body"),
            (new { kind = "Outage", audience = "Everyone", title = "Hello", showFrom = now, showUntil = now }, "showUntil"),
        })
        {
            var response = await Manager.PostAsync(Url, wrong);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(field, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }
    }
}
