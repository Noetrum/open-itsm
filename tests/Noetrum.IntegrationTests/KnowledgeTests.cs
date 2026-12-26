using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.Knowledge.Application;
using Noetrum.Modules.Knowledge.Domain;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

public sealed class KnowledgeTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Articles = "/api/v1/knowledge/articles";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public KnowledgeTests(PostgresFixture postgres)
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

    private ApiClient Requester => new(_http!, "kb-reader");

    private ApiClient Agent => new(_http!, "kb-agent", "itsm-agents");

    private ApiClient Manager => new(_http!, "kb-manager", "itsm-knowledge-managers");

    private ApiClient DeskManager => new(_http!, "kb-desk", "itsm-desk-managers");

    private ApiClient ConfigAdmin => new(_http!, "kb-config", "itsm-config-admins");

    private static async Task<(ArticleDto Article, string ETag)> ReadAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return ((await response.Content.ReadFromJsonAsync<ArticleDto>(ApiClient.Json, Ct))!, response.Headers.ETag!.ToString());
    }

    private static string Token() => $"kb{Guid.NewGuid():N}"[..14];

    [Fact]
    public async Task Drafts_stay_with_writers_until_published_to_their_audience_and_retired()
    {
        _postgres.SkipIfUnavailable();
        var token = Token();
        var (draft, etag) = await ReadAsync(await Agent.PostAsync(Articles, new { title = $"Reset a VPN token {token}", body = "1. Open the portal.\n2. Choose Reset." }), HttpStatusCode.Created);
        Assert.Equal((ArticleStatus.Draft, ArticleAudience.Internal), (draft.Status, draft.Audience));
        Assert.Matches("^KB\\d{6,}$", draft.Number);
        var url = $"{Articles}/{draft.Id}";

        // Readers can't see drafts at all; writers can, but only knowledge managers publish.
        Assert.Equal(HttpStatusCode.NotFound, (await Requester.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Requester.PostAsync(Articles, new { title = "x", body = "y" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.SendIfMatchAsync(HttpMethod.Post, $"{url}/publish", null, etag)).StatusCode);

        (_, etag) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Post, $"{url}/publish", null, etag));

        // Published to Internal: still hidden from readers.
        Assert.Equal(HttpStatusCode.NotFound, (await Requester.GetAsync(url)).StatusCode);

        // What's published changes through a revision that a knowledge manager publishes.
        var edit = new { title = $"Reset a VPN token {token}", body = "1. Open the portal.\n2. Choose Reset.", audience = "Public" };
        Assert.Equal(HttpStatusCode.Conflict, (await Agent.SendIfMatchAsync(HttpMethod.Put, url, edit, etag)).StatusCode);
        var (revision, revEtag) = await ReadRevisionAsync(await Agent.PostAsync($"{url}/revisions", new { }), HttpStatusCode.Created);
        (_, revEtag) = await ReadRevisionAsync(await Agent.SendIfMatchAsync(HttpMethod.Put, $"{url}/revisions/{revision.Id}", edit, revEtag));
        (_, etag) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Post, $"{url}/revisions/{revision.Id}/publish", null, revEtag));

        var (seen, _) = await ReadAsync(await Requester.GetAsync(url));
        Assert.Equal(ArticleAudience.Public, seen.Audience);
        Assert.Contains((await Requester.GetJsonAsync<ArticlePage>($"{Articles}?q={token}")).Items, a => a.Id == draft.Id);

        Assert.Equal(HttpStatusCode.Conflict, (await Manager.SendIfMatchAsync(HttpMethod.Delete, url, null, etag)).StatusCode);
        (var retired, etag) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Post, $"{url}/retire", null, etag));
        Assert.Equal(ArticleStatus.Retired, retired.Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Requester.GetAsync(url)).StatusCode);
        Assert.DoesNotContain((await Requester.GetJsonAsync<ArticlePage>($"{Articles}?q={token}")).Items, a => a.Id == draft.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await Manager.SendIfMatchAsync(HttpMethod.Post, $"{url}/retire", null, etag)).StatusCode);

        // Restoring publishes it again.
        var (restored, _) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Post, $"{url}/publish", null, etag));
        Assert.Equal((ArticleStatus.Published, (DateTimeOffset?)null), (restored.Status, restored.RetiredAt));
    }

    [Fact]
    public async Task Readers_list_and_search_only_published_public_articles_best_match_first()
    {
        _postgres.SkipIfUnavailable();
        var token = Token();
        async Task<Guid> PublishedAsync(string title, string body, string audience)
        {
            var (article, etag) = await ReadAsync(await Agent.PostAsync(Articles, new { title, body, audience }), HttpStatusCode.Created);
            await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Post, $"{Articles}/{article.Id}/publish", null, etag));
            return article.Id;
        }

        var inBody = await PublishedAsync("Printer troubleshooting", $"If the {token} light blinks, power cycle it.", "Public");
        var inTitle = await PublishedAsync($"The {token} light", "What the light means.", "Public");
        await PublishedAsync($"Internal {token} runbook", "Staff only.", "Internal");
        var (draft, _) = await ReadAsync(await Agent.PostAsync(Articles, new { title = $"Draft {token}", body = "Not yet.", audience = "Public" }), HttpStatusCode.Created);

        var found = (await Requester.GetJsonAsync<ArticlePage>($"{Articles}?q={token}")).Items;
        Assert.Equal([inTitle, inBody], found.Select(a => a.Id));
        Assert.Null((await Requester.GetJsonAsync<ArticlePage>($"{Articles}?q={token}")).NextBefore);

        // Writers see the internal article and the draft too, and can narrow by status.
        Assert.Equal(4, (await Agent.GetJsonAsync<ArticlePage>($"{Articles}?q={token}")).Items.Count);
        Assert.Equal([draft.Id], (await Agent.GetJsonAsync<ArticlePage>($"{Articles}?q={token}&status=Draft")).Items.Select(a => a.Id));

        // Asking a reader's list for drafts returns nothing.
        Assert.DoesNotContain((await Requester.GetJsonAsync<ArticlePage>($"{Articles}?status=Draft&limit=100")).Items, a => a.Id == draft.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await Requester.GetAsync($"{Articles}?q=%00")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Requester.GetAsync($"{Articles}?limit=0")).StatusCode);
    }

    [Fact]
    public async Task Writes_are_validated_and_need_the_current_etag()
    {
        _postgres.SkipIfUnavailable();
        Assert.Equal(HttpStatusCode.BadRequest, (await Agent.PostAsync(Articles, new { title = " ", body = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Agent.PostAsync(Articles, new { title = "Bad\u0007", body = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Agent.PostAsync(Articles, new { title = "ok", body = new string('x', Article.BodyMaxLength + 1) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Agent.PostAsync(Articles, new { title = "ok", body = "x", audience = 7 })).StatusCode);

        var (draft, etag) = await ReadAsync(await Agent.PostAsync(Articles, new { title = "Draft", body = "Text" }), HttpStatusCode.Created);
        var url = $"{Articles}/{draft.Id}";
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Agent.PutAsync(url, new { title = "New", body = "Text" })).StatusCode);
        var (edited, _) = await ReadAsync(await Agent.SendIfMatchAsync(HttpMethod.Put, url, new { title = "New", body = "Text\r\nmore" }, etag));
        Assert.Equal(("New", "Text\nmore"), (edited.Title, edited.Body));
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Agent.SendIfMatchAsync(HttpMethod.Put, url, new { title = "Stale", body = "Text" }, etag)).StatusCode);

        var (_, current) = await ReadAsync(await Agent.GetAsync(url));
        Assert.Equal(HttpStatusCode.NoContent, (await Agent.SendIfMatchAsync(HttpMethod.Delete, url, null, current)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Agent.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Only_the_author_or_a_knowledge_manager_changes_a_draft()
    {
        _postgres.SkipIfUnavailable();
        var colleague = new ApiClient(_http!, "kb-colleague", "itsm-agents");
        var (draft, etag) = await ReadAsync(await Agent.PostAsync(Articles, new { title = "Printer setup", body = "Steps" }), HttpStatusCode.Created);
        var url = $"{Articles}/{draft.Id}";

        // Other writers can read the draft but not change or delete it.
        await ReadAsync(await colleague.GetAsync(url));
        Assert.Equal(HttpStatusCode.Forbidden, (await colleague.SendIfMatchAsync(HttpMethod.Put, url, new { title = "Mine now", body = "Steps" }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await colleague.SendIfMatchAsync(HttpMethod.Delete, url, null, etag)).StatusCode);

        // Knowledge managers can.
        (_, etag) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Put, url, new { title = "Printer setup (edited)", body = "Steps" }, etag));
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.SendIfMatchAsync(HttpMethod.Delete, url, null, etag)).StatusCode);
    }

    private static async Task<(ArticleRevisionDto Revision, string ETag)> ReadRevisionAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return ((await response.Content.ReadFromJsonAsync<ArticleRevisionDto>(ApiClient.Json, Ct))!, response.Headers.ETag!.ToString());
    }

    [Fact]
    public async Task Drafts_go_through_review_before_publishing()
    {
        _postgres.SkipIfUnavailable();
        var colleague = new ApiClient(_http!, "kb-colleague-2", "itsm-agents");
        var (draft, etag) = await ReadAsync(await Agent.PostAsync(Articles, new { title = "Map a network drive", body = "Steps" }), HttpStatusCode.Created);
        var url = $"{Articles}/{draft.Id}";

        Assert.Equal(HttpStatusCode.Forbidden, (await colleague.SendIfMatchAsync(HttpMethod.Post, $"{url}/submit", null, etag)).StatusCode);
        (var inReview, etag) = await ReadAsync(await Agent.SendIfMatchAsync(HttpMethod.Post, $"{url}/submit", null, etag));
        Assert.Equal(ArticleStatus.InReview, inReview.Status);

        // In review, only knowledge managers change it; they can send it back.
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.SendIfMatchAsync(HttpMethod.Put, url, new { title = "Map a drive", body = "Steps" }, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.SendIfMatchAsync(HttpMethod.Post, $"{url}/return", null, etag)).StatusCode);
        (var returned, etag) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Post, $"{url}/return", null, etag));
        Assert.Equal(ArticleStatus.Draft, returned.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Manager.SendIfMatchAsync(HttpMethod.Post, $"{url}/return", null, etag)).StatusCode);

        (_, etag) = await ReadAsync(await Agent.SendIfMatchAsync(HttpMethod.Put, url, new { title = "Map a network drive", body = "1. Open Explorer." }, etag));
        (_, etag) = await ReadAsync(await Agent.SendIfMatchAsync(HttpMethod.Post, $"{url}/submit", null, etag));
        var (published, _) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Post, $"{url}/publish", null, etag));
        Assert.Equal(ArticleStatus.Published, published.Status);

        // Publishing starts the article's history.
        var history = Assert.Single(await Agent.GetJsonAsync<List<ArticleRevisionSummaryDto>>($"{url}/revisions"));
        Assert.Equal((1, RevisionStatus.Published), (history.Number, history.Status));
    }

    [Fact]
    public async Task Published_articles_change_through_revisions()
    {
        _postgres.SkipIfUnavailable();
        var colleague = new ApiClient(_http!, "kb-colleague-3", "itsm-agents");
        var token = Token();
        var (draft, etag) = await ReadAsync(await Manager.PostAsync(Articles, new { title = $"Join Wi-Fi {token}", body = "Old steps", audience = "Public" }), HttpStatusCode.Created);
        var url = $"{Articles}/{draft.Id}";
        (_, etag) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Post, $"{url}/publish", null, etag));

        // Direct edits are refused, even for managers.
        Assert.Equal(HttpStatusCode.Conflict, (await Manager.SendIfMatchAsync(HttpMethod.Put, url, new { title = "x", body = "y" }, etag)).StatusCode);

        var (revision, revEtag) = await ReadRevisionAsync(await Agent.PostAsync($"{url}/revisions", new { }), HttpStatusCode.Created);
        Assert.Equal((2, RevisionStatus.Draft, "Old steps"), (revision.Number, revision.Status, revision.Body));
        Assert.Equal(HttpStatusCode.Conflict, (await colleague.PostAsync($"{url}/revisions", new { })).StatusCode);
        var revUrl = $"{url}/revisions/{revision.Id}";

        Assert.Equal(HttpStatusCode.Forbidden, (await colleague.SendIfMatchAsync(HttpMethod.Put, revUrl, new { title = $"Join Wi-Fi {token}", body = "Hijacked" }, revEtag)).StatusCode);
        (_, revEtag) = await ReadRevisionAsync(await Agent.SendIfMatchAsync(HttpMethod.Put, revUrl, new { title = $"Join Wi-Fi {token}", body = "New steps", audience = "Public" }, revEtag));

        // Readers still see the live text and nothing of the pending change; writers see that a change is open.
        var (live, _) = await ReadAsync(await Requester.GetAsync(url));
        Assert.Equal(("Old steps", (Guid?)null), (live.Body, live.OpenRevisionId));
        Assert.Equal(revision.Id, (await ReadAsync(await Agent.GetAsync(url))).Article.OpenRevisionId);
        Assert.Equal(HttpStatusCode.Forbidden, (await Requester.GetAsync($"{url}/revisions")).StatusCode);

        (_, revEtag) = await ReadRevisionAsync(await Agent.SendIfMatchAsync(HttpMethod.Post, $"{revUrl}/submit", null, revEtag));
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.SendIfMatchAsync(HttpMethod.Put, revUrl, new { title = "x", body = "y" }, revEtag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.SendIfMatchAsync(HttpMethod.Post, $"{revUrl}/publish", null, revEtag)).StatusCode);

        var (updated, _) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Post, $"{revUrl}/publish", null, revEtag));
        Assert.Equal(("New steps", (Guid?)null), (updated.Body, updated.OpenRevisionId));
        Assert.Equal("New steps", (await ReadAsync(await Requester.GetAsync(url))).Article.Body);

        var history = await Agent.GetJsonAsync<List<ArticleRevisionSummaryDto>>($"{url}/revisions");
        Assert.Equal([2, 1], history.Select(r => r.Number));
        Assert.All(history, r => Assert.Equal(RevisionStatus.Published, r.Status));
        var (_, publishedEtag) = await ReadRevisionAsync(await Agent.GetAsync(revUrl));
        Assert.Equal(HttpStatusCode.Conflict, (await Manager.SendIfMatchAsync(HttpMethod.Delete, revUrl, null, publishedEtag)).StatusCode);

        // An unwanted change is discarded by its author.
        var (next, nextEtag) = await ReadRevisionAsync(await colleague.PostAsync($"{url}/revisions", new { }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.SendIfMatchAsync(HttpMethod.Delete, $"{url}/revisions/{next.Id}", null, nextEtag)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await colleague.SendIfMatchAsync(HttpMethod.Delete, $"{url}/revisions/{next.Id}", null, nextEtag)).StatusCode);
        Assert.Null((await ReadAsync(await Agent.GetAsync(url))).Article.OpenRevisionId);
    }

    [Fact]
    public async Task Work_items_link_to_articles_and_each_side_keeps_its_access_rules()
    {
        _postgres.SkipIfUnavailable();
        var token = Token();
        var (help, helpEtag) = await ReadAsync(await Manager.PostAsync(Articles, new { title = $"Fix printer jams {token}", body = "Open tray 2.", audience = "Public" }), HttpStatusCode.Created);
        (_, helpEtag) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Post, $"{Articles}/{help.Id}/publish", null, helpEtag));
        var (draft, draftEtag) = await ReadAsync(await Agent.PostAsync(Articles, new { title = $"Printer firmware notes {token}", body = "Internal only." }), HttpStatusCode.Created);

        var raised = await DeskManager.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "Printer jams", requesterId = await Requester.PersonIdAsync() });
        var incident = (await raised.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
        var links = $"/api/v1/work-items/{incident.Id}/articles";

        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PutAsync($"{links}/{help.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PutAsync($"{links}/{help.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await DeskManager.PutAsync($"{links}/{draft.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DeskManager.PutAsync($"{links}/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(2, (await DeskManager.GetJsonAsync<List<ArticleSummaryDto>>(links)).Count);

        // The requester sees the public article on their incident, but not the internal draft, and can't change links.
        Assert.Equal(help.Id, Assert.Single(await Requester.GetJsonAsync<List<ArticleSummaryDto>>(links)).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await Requester.PutAsync($"{links}/{help.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Requester.DeleteAsync($"{links}/{help.Id}")).StatusCode);

        // The agent reads every article but not this (unassigned) incident: it looks like it doesn't exist.
        Assert.Equal(HttpStatusCode.NotFound, (await Agent.GetAsync(links)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Agent.PutAsync($"{links}/{help.Id}")).StatusCode);

        // From the article's side, people see only the work items they may read, and only for articles they may read.
        var helped = $"{Articles}/{help.Id}/work-items";
        Assert.Equal(incident.Number, Assert.Single(await DeskManager.GetJsonAsync<List<ArticleWorkItemDto>>(helped)).Number);
        Assert.Equal(incident.Number, Assert.Single(await Requester.GetJsonAsync<List<ArticleWorkItemDto>>(helped)).Number);
        Assert.Empty(await Agent.GetJsonAsync<List<ArticleWorkItemDto>>(helped));
        Assert.Equal(HttpStatusCode.NotFound, (await Requester.GetAsync($"{Articles}/{draft.Id}/work-items")).StatusCode);

        // Retired articles can't be linked again, and deleting a draft removes its links.
        Assert.Equal(HttpStatusCode.NoContent, (await DeskManager.DeleteAsync($"{links}/{help.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeskManager.DeleteAsync($"{links}/{help.Id}")).StatusCode);
        await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Post, $"{Articles}/{help.Id}/retire", null, helpEtag));
        Assert.Equal(HttpStatusCode.Conflict, (await DeskManager.PutAsync($"{links}/{help.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Agent.SendIfMatchAsync(HttpMethod.Delete, $"{Articles}/{draft.Id}", null, draftEtag)).StatusCode);
        Assert.Empty(await DeskManager.GetJsonAsync<List<ArticleSummaryDto>>(links));
    }

    [Fact]
    public async Task Articles_are_filed_under_categories_from_an_admin_list()
    {
        _postgres.SkipIfUnavailable();
        var token = Token();
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(Articles, new { title = $"x {token}", body = "y", category = "nope" })).StatusCode);

        var (article, etag) = await ReadAsync(await Manager.PostAsync(Articles, new { title = $"Map a network drive {token}", body = "Steps.", audience = "Public", category = "how_to" }), HttpStatusCode.Created);
        Assert.Equal("how_to", article.Category);
        var url = $"{Articles}/{article.Id}";

        // Omitting the category keeps it; "" clears it.
        (article, etag) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Put, url, new { title = article.Title, body = "Better steps." }, etag));
        Assert.Equal("how_to", article.Category);
        (_, etag) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Put, url, new { title = article.Title, body = "Better steps.", category = "network" }, etag));
        (_, etag) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Post, $"{url}/publish", null, etag));

        Assert.Equal(article.Id, Assert.Single((await Requester.GetJsonAsync<ArticlePage>($"{Articles}?category=network&q={token}")).Items).Id);
        Assert.Empty((await Requester.GetJsonAsync<ArticlePage>($"{Articles}?category=hardware&q={token}")).Items);
        Assert.Equal("network", Assert.Single((await Requester.GetJsonAsync<ArticlePage>($"{Articles}?q={token}")).Items).Category);

        // A revision carries the category and changes it when published.
        var (revision, revEtag) = await ReadRevisionAsync(await Manager.PostAsync($"{url}/revisions", new { }), HttpStatusCode.Created);
        Assert.Equal("network", revision.Category);
        var revUrl = $"{url}/revisions/{revision.Id}";
        (_, revEtag) = await ReadRevisionAsync(await Manager.SendIfMatchAsync(HttpMethod.Put, revUrl, new { title = article.Title, body = "Best steps.", category = "" }, revEtag));
        var (published, _) = await ReadAsync(await Manager.SendIfMatchAsync(HttpMethod.Post, $"{revUrl}/publish", null, revEtag));
        Assert.Null(published.Category);

        // Admins edit the list's values, but can't rename or delete it while knowledge relies on it.
        var list = await ConfigAdmin.GetAsync("/api/v1/lists/knowledge_category");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Post, "/api/v1/lists/knowledge_category/rename", new { key = "kb_topics" }, list.Headers.ETag!.Tag)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, "/api/v1/lists/knowledge_category", null, list.Headers.ETag!.Tag)).StatusCode);
    }
}
