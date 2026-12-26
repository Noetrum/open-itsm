using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Full-text search over work items and their notes, against real Postgres.</summary>
public sealed class SearchTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public SearchTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString);
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Alice => new(_http!, "alice");

    private ApiClient Bob => new(_http!, "bob");

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient Agent(string subject, string groupExternalId) => new(_http!, subject, $"itsm-agents,{groupExternalId}");

    /// <summary>A letters-only word no other test uses, so searches only see this test's items.</summary>
    private static string Word() => "zz" + string.Concat(Guid.NewGuid().ToString("N").Select(c => (char)('a' + (c % 26))));

    private async Task<(Guid Id, string ExternalId)> CreateLinkedGroupAsync()
    {
        var key = $"srch-{Guid.NewGuid():N}"[..20];
        var response = await Root.PostAsync("/api/v1/groups", new { key, name = "Search desk", externalId = $"idp-{key}" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<Guid>(), $"idp-{key}");
    }

    private async Task<WorkItemDto> CreateAsync(string title, string? description = null, Guid? groupId = null)
    {
        var response = await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title, description, requesterId = await Alice.PersonIdAsync(), assignmentGroupId = groupId });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
    }

    /// <summary>Matching ids, sorted so assertions don't depend on creation order within a millisecond.</summary>
    private static async Task<List<Guid>> SearchAsync(ApiClient client, string q, string path = WorkItems) =>
        [.. (await client.GetJsonAsync<WorkItemPage>($"{path}?q={Uri.EscapeDataString(q)}")).Items.Select(i => i.Id).Order()];

    private static List<Guid> Sorted(params Guid[] ids) => [.. ids.Order()];

    [Fact]
    public async Task Search_matches_title_description_and_number_with_web_search_syntax()
    {
        _postgres.SkipIfUnavailable();
        var word = Word();
        var other = Word();
        var inTitle = await CreateAsync($"Printer {word} jammed");
        var inDescription = await CreateAsync("Paper everywhere", $"The {word} tray is stuck and {other} too.");
        await CreateAsync("Unrelated");

        Assert.Equal(Sorted(inDescription.Id, inTitle.Id), await SearchAsync(DeskManager, word));
        Assert.Equal(Sorted(inDescription.Id, inTitle.Id), await SearchAsync(DeskManager, word.ToUpperInvariant()));
        Assert.Equal([inDescription.Id], await SearchAsync(DeskManager, $"{word} {other}"));
        Assert.Equal([inTitle.Id], await SearchAsync(DeskManager, $"{word} -{other}"));
        Assert.Equal([inTitle.Id], await SearchAsync(DeskManager, $"\"{word} jammed\""));
        var digits = inTitle.Number.TrimStart('I', 'N', 'C');
        Assert.Equal([inTitle.Id], await SearchAsync(DeskManager, inTitle.Number));
        Assert.Equal([inTitle.Id], await SearchAsync(DeskManager, inTitle.Number.ToLowerInvariant()));
        Assert.Equal([inTitle.Id], await SearchAsync(DeskManager, $"#{digits.TrimStart('0')}"));
        Assert.Equal([inTitle.Id], await SearchAsync(DeskManager, $"INC-{digits}"));

        // The typed endpoint and other filters combine with search.
        Assert.Equal(Sorted(inDescription.Id, inTitle.Id), await SearchAsync(DeskManager, word, "/api/v1/types/incident/items"));
        Assert.Empty((await DeskManager.GetJsonAsync<WorkItemPage>($"{WorkItems}?status=resolved&q={word}")).Items);
    }

    [Fact]
    public async Task Search_never_reveals_items_or_internal_notes_the_caller_cannot_read()
    {
        _postgres.SkipIfUnavailable();
        var (groupId, groupExternalId) = await CreateLinkedGroupAsync();
        var item = await CreateAsync("Laptop will not boot", groupId: groupId);
        var titleWord = Word();
        var publicWord = Word();
        var internalWord = Word();
        var routed = await CreateAsync($"Monitor {titleWord}", groupId: groupId);
        var nina = Agent("nina-search", groupExternalId);
        var outsider = Agent("olga-search", $"idp-elsewhere-{Guid.NewGuid():N}");

        Assert.Equal(HttpStatusCode.Created, (await nina.PostAsync($"{WorkItems}/{item.Id}/notes", new { body = $"Reply: {publicWord}", visibility = "Public" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await nina.PostAsync($"{WorkItems}/{item.Id}/notes", new { body = $"Suspect {internalWord} firmware", visibility = "Internal" })).StatusCode);

        // The requester finds public notes on their item but not internal ones.
        Assert.Equal([item.Id], await SearchAsync(Alice, publicWord));
        Assert.Empty(await SearchAsync(Alice, internalWord));

        // Agents with internal access to the item find internal notes.
        Assert.Equal([item.Id], await SearchAsync(nina, internalWord));
        Assert.Equal([item.Id], await SearchAsync(DeskManager, internalWord));

        // Someone who can't read the item finds nothing, however they search.
        Assert.Empty(await SearchAsync(Bob, titleWord));
        Assert.Empty(await SearchAsync(Bob, publicWord));
        Assert.Empty(await SearchAsync(Bob, routed.Number));
        Assert.Empty(await SearchAsync(outsider, internalWord));
        Assert.Empty(await SearchAsync(outsider, titleWord));
    }

    [Fact]
    public async Task Search_text_is_validated()
    {
        _postgres.SkipIfUnavailable();
        var item = await CreateAsync($"Blank search {Word()}");

        var tooLong = await DeskManager.GetAsync($"{WorkItems}?q={new string('a', WorkItemService.SearchMaxLength + 1)}");
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Contains("\"q\"", await tooLong.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.GetAsync($"{WorkItems}?q=a%00b")).StatusCode);

        // Blank search is no search; punctuation alone matches nothing rather than failing.
        Assert.Contains(item.Id, await SearchAsync(DeskManager, "   "));
        Assert.Empty(await SearchAsync(DeskManager, "&|!():*"));
    }
}
