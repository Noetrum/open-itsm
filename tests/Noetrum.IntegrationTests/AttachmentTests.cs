using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Files on work items: who may see, add and remove them, and what is refused.</summary>
public sealed class AttachmentTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";
    private static readonly byte[] Content = [0, 1, 2, 253, 254, 255];
    private readonly PostgresFixture _postgres;
    private readonly HttpClient? _http;

    public AttachmentTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _http = postgres.ConnectionString is null ? null : postgres.Host.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Alice => new(_http!, "att-alice");

    private ApiClient DeskManager => new(_http!, "att-desk", "itsm-desk-managers");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private async Task<string> AlicesTicketAsync()
    {
        var item = await ReadAsync<WorkItemDto>(await Alice.PostAsync(WorkItems, new { typeKey = "incident", title = "Screen flickers" }), HttpStatusCode.Created);
        return $"{WorkItems}/{item.Id}/attachments";
    }

    private static async Task<AttachmentDto> AddAsync(ApiClient client, string url, string name = "photo.png", string visibility = "Public", byte[]? content = null) =>
        await ReadAsync<AttachmentDto>(await client.UploadAsync($"{url}?fileName={Uri.EscapeDataString(name)}&visibility={visibility}", content ?? Content), HttpStatusCode.Created);

    private static async Task<string> RefusalAsync(HttpResponseMessage response, string field)
    {
        var problem = await ReadAsync<JsonObject>(response, HttpStatusCode.BadRequest);
        return problem["errors"]![field]![0]!.GetValue<string>();
    }

    [Fact]
    public async Task Requesters_attach_files_that_the_desk_downloads_unchanged()
    {
        _postgres.SkipIfUnavailable();
        var url = await AlicesTicketAsync();
        var added = await AddAsync(Alice, url, "C:\\pictures\\Bildschirm für IT.html");
        Assert.Equal(("Bildschirm für IT.html", 6L, true), (added.FileName, added.Size, added.CanRemove));

        var listed = Assert.Single(await DeskManager.GetJsonAsync<List<AttachmentDto>>(url));
        Assert.Equal((added.Id, added.Sha256, await Alice.PersonIdAsync()), (listed.Id, listed.Sha256, listed.UploadedBy.PersonId));

        var download = await DeskManager.GetAsync($"{url}/{added.Id}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(Content, await download.Content.ReadAsByteArrayAsync(Ct));

        // Even an HTML page is only ever a download, so it can't run in the app's origin.
        Assert.Equal("application/octet-stream", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("Bildschirm für IT.html", download.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal("nosniff", Assert.Single(download.Headers.GetValues("X-Content-Type-Options")));
    }

    [Fact]
    public async Task Internal_files_stay_hidden_from_the_requester()
    {
        _postgres.SkipIfUnavailable();
        var url = await AlicesTicketAsync();
        var secret = await AddAsync(DeskManager, url, "analysis.txt", "Internal");

        Assert.Empty(await Alice.GetJsonAsync<List<AttachmentDto>>(url));
        Assert.Equal(HttpStatusCode.NotFound, (await Alice.GetAsync($"{url}/{secret.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Alice.DeleteAsync($"{url}/{secret.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Alice.UploadAsync($"{url}?fileName=a.txt&visibility=Internal", Content)).StatusCode);
        Assert.Single(await DeskManager.GetJsonAsync<List<AttachmentDto>>(url));
    }

    [Fact]
    public async Task Strangers_and_other_tickets_reach_nothing()
    {
        _postgres.SkipIfUnavailable();
        var url = await AlicesTicketAsync();
        var file = await AddAsync(Alice, url);
        var mallory = new ApiClient(_http!, "att-mallory");

        Assert.Equal(HttpStatusCode.NotFound, (await mallory.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mallory.GetAsync($"{url}/{file.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mallory.UploadAsync($"{url}?fileName=a.txt&visibility=Public", Content)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mallory.DeleteAsync($"{url}/{file.Id}")).StatusCode);

        // A file is only found through its own ticket.
        var mallorys = await ReadAsync<WorkItemDto>(await mallory.PostAsync(WorkItems, new { typeKey = "incident", title = "Mine" }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.NotFound, (await mallory.GetAsync($"{WorkItems}/{mallorys.Id}/attachments/{file.Id}")).StatusCode);

        // Auditors read every ticket, and add nothing.
        var auditor = new ApiClient(_http!, "att-auditor", "itsm-auditors");
        Assert.False(Assert.Single(await auditor.GetJsonAsync<List<AttachmentDto>>(url)).CanRemove);
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.DeleteAsync($"{url}/{file.Id}")).StatusCode);
    }

    [Fact]
    public async Task People_remove_their_own_files_and_managers_anyones()
    {
        _postgres.SkipIfUnavailable();
        var url = await AlicesTicketAsync();
        var hers = await AddAsync(Alice, url, "mine.txt");
        var also = await AddAsync(Alice, url, "password.txt");
        var desks = await AddAsync(DeskManager, url, "guide.pdf");

        Assert.Equal(["guide.pdf", "password.txt", "mine.txt"], (await Alice.GetJsonAsync<List<AttachmentDto>>(url)).Select(f => f.FileName));
        Assert.Equal(HttpStatusCode.Forbidden, (await Alice.DeleteAsync($"{url}/{desks.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Alice.DeleteAsync($"{url}/{hers.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeskManager.DeleteAsync($"{url}/{also.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Alice.GetAsync($"{url}/{hers.Id}")).StatusCode);
        Assert.Equal(desks.Id, Assert.Single(await Alice.GetJsonAsync<List<AttachmentDto>>(url)).Id);
    }

    [Fact]
    public async Task Unusable_files_are_refused_with_a_reason()
    {
        _postgres.SkipIfUnavailable();
        var url = await AlicesTicketAsync();
        Assert.Contains(".exe", await RefusalAsync(await Alice.UploadAsync($"{url}?fileName=setup.exe&visibility=Public", Content), "fileName"), StringComparison.Ordinal);
        await RefusalAsync(await Alice.UploadAsync($"{url}?visibility=Public", Content), "fileName");
        await RefusalAsync(await Alice.UploadAsync($"{url}?fileName=a.txt", Content), "visibility");
        await RefusalAsync(await Alice.UploadAsync($"{url}?fileName=a.txt&visibility=Public", []), "file");

        const int limit = 10 * 1024 * 1024;
        Assert.Contains("10 MB", await RefusalAsync(await Alice.UploadAsync($"{url}?fileName=a.bin&visibility=Public", new byte[limit + 1]), "file"), StringComparison.Ordinal);
        Assert.Equal(limit, (await AddAsync(Alice, url, "a.bin", content: new byte[limit])).Size);
    }

    [Fact]
    public async Task A_ticket_holds_a_limited_number_of_files()
    {
        _postgres.SkipIfUnavailable();
        var url = await AlicesTicketAsync();
        for (var i = 0; i < 20; i++)
        {
            await AddAsync(Alice, url, $"{i}.txt");
        }

        Assert.Equal(HttpStatusCode.Conflict, (await Alice.UploadAsync($"{url}?fileName=more.txt&visibility=Public", Content)).StatusCode);
    }
}
