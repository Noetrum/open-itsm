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

        _factory = postgres.Host;
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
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

    private async Task<WorkItemDto> CreateAsync(string title, string? description = null, Guid? groupId = null, int? priority = null)
    {
        var response = await DeskManager.PostAsync(WorkItems, new { typeKey = "incident", title, description, requesterId = await Alice.PersonIdAsync(), assignmentGroupId = groupId, priority });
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

    [Fact]
    public async Task Search_text_can_hold_conditions_on_fields()
    {
        _postgres.SkipIfUnavailable();
        var word = Word();
        var (groupId, externalId) = await CreateLinkedGroupAsync();
        var urgent = await CreateAsync($"Printer {word}", groupId: groupId, priority: 1);
        var normal = await CreateAsync($"Scanner {word}");
        var response = await DeskManager.PostAsync(WorkItems, new { typeKey = "problem", title = $"Cause {word}" });
        var problem = (await response.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;

        Assert.Equal(Sorted(urgent.Id, normal.Id), await SearchAsync(DeskManager, $"type:incident {word}"));
        Assert.Equal(Sorted(urgent.Id, normal.Id, problem.Id), await SearchAsync(DeskManager, $"type:incident,problem {word} state:open"));
        Assert.Equal([problem.Id], await SearchAsync(DeskManager, $"{word} -type:incident"));
        Assert.Equal([urgent.Id], await SearchAsync(DeskManager, $"title:{word.ToUpperInvariant()} priority:P1"));
        Assert.Equal(Sorted(normal.Id, problem.Id), await SearchAsync(DeskManager, $"title:{word} priority>1 updated:1d"));
        Assert.Equal([urgent.Id], await SearchAsync(DeskManager, $"{word} group:\"search DESK\""));
        Assert.Equal(Sorted(normal.Id, problem.Id), await SearchAsync(DeskManager, $"{word} group:none"));
        Assert.Empty(await SearchAsync(DeskManager, $"{word} assignee:me"));
        Assert.Empty(await SearchAsync(DeskManager, $"{word} requester:\"nobody has this name\""));
        Assert.Empty(await SearchAsync(DeskManager, $"{word} status:closed"));
        Assert.Equal([problem.Id], await SearchAsync(DeskManager, $"title:{word} requester:me"));

        // Conditions only narrow what the caller may read.
        Assert.Equal([urgent.Id], await SearchAsync(Agent("search-field-agent", externalId), $"title:{word}"));
        Assert.Empty(await SearchAsync(Bob, $"title:{word}"));

        // Everything that takes the list's search understands them too.
        var groups = await DeskManager.GetJsonAsync<JsonObject>($"{WorkItems}/groups?by=priority&q={Uri.EscapeDataString($"type:incident {word}")}");
        Assert.Equal(2, (int)groups["total"]!);

        foreach (var bad in new[] { "type:nonsense", "priority:high", "type:incident or type:problem", "created:none" })
        {
            var refused = await DeskManager.GetAsync($"{WorkItems}?q={Uri.EscapeDataString(bad)}");
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.True((await refused.Content.ReadFromJsonAsync<JsonObject>(ApiClient.Json, Ct))!["errors"]!.AsObject().ContainsKey("q"));
        }
    }

    [Fact]
    public async Task An_excluded_word_counts_wherever_it_is_in_the_item()
    {
        _postgres.SkipIfUnavailable();
        var word = Word();
        var unwanted = Word();
        var inTitle = await CreateAsync($"{word} {unwanted}");
        var inNote = await CreateAsync($"{word} in the title");
        var inInternalNote = await CreateAsync($"{word} again");
        var without = await CreateAsync($"{word} only");
        Assert.Equal(HttpStatusCode.Created, (await DeskManager.PostAsync($"{WorkItems}/{inTitle.Id}/notes", new { body = $"{word} restarted", visibility = "Public" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await DeskManager.PostAsync($"{WorkItems}/{inNote.Id}/notes", new { body = $"The {unwanted}", visibility = "Public" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await DeskManager.PostAsync($"{WorkItems}/{inInternalNote.Id}/notes", new { body = $"The {unwanted}", visibility = "Internal" })).StatusCode);

        Assert.Equal([without.Id], await SearchAsync(DeskManager, $"{word} -{unwanted}"));
        Assert.Equal([without.Id], await SearchAsync(DeskManager, $"title:{word} -{unwanted}"));
        Assert.Equal(Sorted(inTitle.Id, without.Id), await SearchAsync(DeskManager, $"{word} -{unwanted} or \"{word} {unwanted}\""));

        // Leaving an item out would tell the requester what an internal note says.
        Assert.Equal(Sorted(inInternalNote.Id, without.Id), await SearchAsync(Alice, $"{word} -{unwanted}"));
    }

    [Fact]
    public async Task An_excluded_number_leaves_out_the_item_it_finds()
    {
        _postgres.SkipIfUnavailable();
        var word = Word();
        var one = await CreateAsync($"{word} one");
        var two = await CreateAsync($"{word} two");

        Assert.Equal([one.Id], await SearchAsync(DeskManager, one.Number));
        Assert.Equal([two.Id], await SearchAsync(DeskManager, $"{word} -{one.Number}"));
        Assert.Equal(Sorted(one.Id, two.Id), await SearchAsync(DeskManager, $"{word} -\"{one.Number}\""));
    }

    [Fact]
    public async Task Alternatives_that_exclude_words_are_limited()
    {
        _postgres.SkipIfUnavailable();
        string Of(int count, string alternative) => $"{WorkItems}?q={Uri.EscapeDataString(string.Join(" or ", Enumerable.Repeat(alternative, count)))}";
        Assert.Equal(HttpStatusCode.OK, (await Alice.GetAsync(Of(5, "a -b"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Alice.GetAsync(Of(6, "a -b"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Alice.GetAsync(Of(30, "a"))).StatusCode);
    }

    [Fact]
    public async Task A_custom_person_field_doesnt_give_away_names_to_people_who_cant_look_them_up()
    {
        _postgres.SkipIfUnavailable();
        var configAdmin = new ApiClient(_http!, "search-config", "itsm-config-admins");
        var type = $"srch_{Guid.NewGuid():N}"[..20];
        Assert.Equal(HttpStatusCode.Created, (await configAdmin.PostAsync("/api/v1/types", new { key = type, name = "Searched", parentKey = "incident" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await configAdmin.PostAsync($"/api/v1/types/{type}/fields", new { key = "signer", label = "Signer", type = "Person" })).StatusCode);
        var bob = await Bob.PersonIdAsync();
        var name = (await DeskManager.GetJsonAsync<JsonObject>($"/api/v1/people/{bob}"))["displayName"]!.GetValue<string>();
        var response = await DeskManager.PostAsync(WorkItems, new { typeKey = type, title = "Signed", requesterId = await Alice.PersonIdAsync(), ext = new { signer = bob } });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var item = (await response.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;

        Assert.Equal([item.Id], await SearchAsync(DeskManager, $"signer:\"{name}\""));
        Assert.Equal([item.Id], await SearchAsync(Alice, $"signer:{bob}"));
        Assert.Empty(await SearchAsync(Alice, "signer:me"));
        foreach (var guess in new[] { $"signer:\"{name}\"", "ext.signer:zzz" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Alice.GetAsync($"{WorkItems}?q={Uri.EscapeDataString(guess)}")).StatusCode);
        }

        var tooMany = "assignee:" + string.Join(',', "abcdefghijk".AsEnumerable());
        Assert.Equal(HttpStatusCode.BadRequest, (await Alice.GetAsync($"{WorkItems}?q={tooMany}")).StatusCode);
    }
}
