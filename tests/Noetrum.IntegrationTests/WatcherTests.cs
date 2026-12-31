using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.Settings.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Following work items: who may follow, see and choose watchers. What they hear is in <see cref="NotificationsTests"/>.</summary>
public sealed class WatcherTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";
    private readonly PostgresFixture _postgres;
    private readonly HttpClient? _http;

    public WatcherTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _http = postgres.ConnectionString is null ? null : postgres.Host.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Alice => new(_http!, "watch-alice");

    private ApiClient Bob => new(_http!, "watch-bob");

    private ApiClient DeskManager => new(_http!, "watch-desk", "itsm-desk-managers");

    private ApiClient OtherManager => new(_http!, "watch-desk-2", "itsm-desk-managers");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private async Task<WorkItemDto> AlicesTicketAsync() =>
        await ReadAsync<WorkItemDto>(await Alice.PostAsync(WorkItems, new { typeKey = "incident", title = "Screen flickers" }), HttpStatusCode.Created);

    [Fact]
    public async Task People_follow_what_they_can_open_and_list_it()
    {
        _postgres.SkipIfUnavailable();
        var item = await AlicesTicketAsync();
        await AlicesTicketAsync();
        var url = $"{WorkItems}/{item.Id}";
        Assert.False((await OtherManager.GetJsonAsync<WatchersDto>($"{url}/watchers")).Watching);

        // Twice is the same as once.
        Assert.True((await ReadAsync<WatchersDto>(await OtherManager.PutAsync($"{url}/watching"))).Watching);
        Assert.Single((await ReadAsync<WatchersDto>(await OtherManager.PutAsync($"{url}/watching"))).People!);
        Assert.Equal(item.Id, Assert.Single((await OtherManager.GetJsonAsync<WorkItemPage>($"{WorkItems}?q=watcher:me")).Items).Id);
        Assert.Equal(1, (await OtherManager.GetJsonAsync<WorkItemGroups>($"{WorkItems}/groups?by=priority&q=watcher:me")).Total);

        Assert.DoesNotContain((await OtherManager.GetJsonAsync<WorkItemPage>($"{WorkItems}?q=-watcher:me")).Items, i => i.Id == item.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await Alice.GetAsync($"{WorkItems}?q=watcher:desk")).StatusCode);

        Assert.False((await ReadAsync<WatchersDto>(await OtherManager.DeleteAsync($"{url}/watching"))).Watching);
        Assert.Empty((await OtherManager.GetJsonAsync<WorkItemPage>($"{WorkItems}?q=watcher:me")).Items);
    }

    [Fact]
    public async Task Requesters_follow_their_ticket_without_seeing_who_else_does()
    {
        _postgres.SkipIfUnavailable();
        var url = $"{WorkItems}/{(await AlicesTicketAsync()).Id}";
        await DeskManager.PutAsync($"{url}/watching");

        var watchers = await ReadAsync<WatchersDto>(await Alice.PutAsync($"{url}/watching"));
        Assert.Equal((true, null, false), (watchers.Watching, watchers.People, watchers.CanManage));
        Assert.Equal(HttpStatusCode.Forbidden, (await Alice.PutAsync($"{url}/watchers/{await Bob.PersonIdAsync()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Alice.DeleteAsync($"{url}/watchers/{await DeskManager.PersonIdAsync()}")).StatusCode);
        Assert.Equal(2, (await DeskManager.GetJsonAsync<WatchersDto>($"{url}/watchers")).People!.Count);
    }

    [Fact]
    public async Task Following_gives_no_access()
    {
        _postgres.SkipIfUnavailable();
        var url = $"{WorkItems}/{(await AlicesTicketAsync()).Id}";
        Assert.Equal(HttpStatusCode.NotFound, (await Bob.PutAsync($"{url}/watching")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Bob.GetAsync($"{url}/watchers")).StatusCode);

        // Someone who can't open the ticket can't be added by others either; nor can someone who doesn't exist.
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PutAsync($"{url}/watchers/{await Bob.PersonIdAsync()}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PutAsync($"{url}/watchers/{Guid.NewGuid()}")).StatusCode);

        var added = await ReadAsync<WatchersDto>(await DeskManager.PutAsync($"{url}/watchers/{await OtherManager.PersonIdAsync()}"));
        Assert.Equal((false, true, 1), (added.Watching, added.CanManage, added.People!.Count));
        Assert.Empty((await ReadAsync<WatchersDto>(await DeskManager.DeleteAsync($"{url}/watchers/{await OtherManager.PersonIdAsync()}"))).People!);
    }

    [Fact]
    public async Task People_without_access_can_be_added_only_while_the_setting_is_on()
    {
        _postgres.SkipIfUnavailable();
        const string setting = "/api/v1/settings/watchers.allow_without_access";
        var root = new ApiClient(_http!, IntegrationFactory.RootSubject);
        var bobId = await Bob.PersonIdAsync();
        var url = $"{WorkItems}/{(await AlicesTicketAsync()).Id}";
        Assert.False((await DeskManager.GetJsonAsync<WatchersDto>($"{url}/watchers")).CanAddWithoutAccess);
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PutAsync($"{url}/watchers/{bobId}")).StatusCode);

        var off = await root.GetJsonAsync<SystemSettingDto>(setting);
        Assert.Equal((true, 0), (off.IsSwitch, off.Value));
        Assert.Equal(HttpStatusCode.OK, (await root.SendIfMatchAsync(HttpMethod.Put, setting, new { value = 1 }, off.Etag)).StatusCode);
        try
        {
            Assert.True((await DeskManager.GetJsonAsync<WatchersDto>($"{url}/watchers")).CanAddWithoutAccess);
            Assert.False((await Alice.GetJsonAsync<WatchersDto>($"{url}/watchers")).CanAddWithoutAccess);

            // It lets staff add them, not people add themselves, and still only people who exist.
            Assert.Equal(HttpStatusCode.NotFound, (await Bob.PutAsync($"{url}/watching")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.PutAsync($"{url}/watchers/{Guid.NewGuid()}")).StatusCode);
            Assert.Equal(bobId, Assert.Single((await ReadAsync<WatchersDto>(await DeskManager.PutAsync($"{url}/watchers/{bobId}"))).People!).Id);
        }
        finally
        {
            var on = await root.GetJsonAsync<SystemSettingDto>(setting);
            await root.SendIfMatchAsync(HttpMethod.Delete, setting, null, on.Etag);
        }

        // They see that they follow it and can stop, whatever the setting says now, and nothing else.
        Assert.Equal(new WatchersDto(true, null, false, false), await Bob.GetJsonAsync<WatchersDto>($"{url}/watchers"));
        Assert.Equal(HttpStatusCode.NotFound, (await Bob.GetAsync(url)).StatusCode);
        Assert.Empty((await Bob.GetJsonAsync<WorkItemPage>($"{WorkItems}?q=watcher:me")).Items);
        Assert.Equal(new WatchersDto(false, null, false, false), await ReadAsync<WatchersDto>(await Bob.DeleteAsync($"{url}/watching")));
        Assert.Equal(HttpStatusCode.NotFound, (await Bob.DeleteAsync($"{url}/watching")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Bob.GetAsync($"{url}/watchers")).StatusCode);
    }
}
