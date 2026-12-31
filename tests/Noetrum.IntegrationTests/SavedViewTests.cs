using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.People.Application;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Personal saved views of the work item list, against real Postgres.</summary>
public sealed class SavedViewTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Views = "/api/v1/me/work-item-views";
    private const string OpenFilter = """{"==":[{"var":"stateCategory"},"New"]}""";

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public SavedViewTests(PostgresFixture postgres)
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

    private static string[] Keys(params string[] keys) => keys;

    private ApiClient Person(string subject) => new(_http!, subject);

    private static async Task<SavedViewDto> CreateAsync(ApiClient client, string name, string filter = OpenFilter, string? search = null)
    {
        var response = await client.PostAsync(Views, new { name, filter, search });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<SavedViewDto>(ApiClient.Json, Ct))!;
    }

    [Fact]
    public async Task Views_are_saved_listed_and_changed_by_their_owner_only()
    {
        _postgres.SkipIfUnavailable();
        var owner = Person($"views-{Guid.NewGuid():N}");
        var other = Person($"views-{Guid.NewGuid():N}");

        var created = await CreateAsync(owner, "  New tickets  ", search: "  printer ");
        Assert.Equal("New tickets", created.Name);
        Assert.Equal("printer", created.Search);
        await CreateAsync(owner, "Another", filter: "true");

        var mine = await owner.GetJsonAsync<List<SavedViewDto>>(Views);
        Assert.Equal(["Another", "New tickets"], mine.Select(v => v.Name));
        Assert.Empty(await other.GetJsonAsync<List<SavedViewDto>>(Views));

        // Another person's view looks missing, whatever they try.
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsync($"{Views}/{created.Id}", new { name = "Mine now", filter = OpenFilter })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"{Views}/{created.Id}")).StatusCode);

        var renamed = await owner.PutAsync($"{Views}/{created.Id}", new { name = "Fresh", filter = """{"==":[{"var":"priority"},1]}""" });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var updated = (await renamed.Content.ReadFromJsonAsync<SavedViewDto>(ApiClient.Json, Ct))!;
        Assert.Equal("Fresh", updated.Name);
        Assert.Null(updated.Search);

        // The saved filter runs as-is against the list.
        var run = await owner.GetAsync($"/api/v1/work-items?filter={Uri.EscapeDataString(updated.Filter)}");
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"{Views}/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync($"{Views}/{created.Id}")).StatusCode);
        Assert.Equal(["Another"], (await owner.GetJsonAsync<List<SavedViewDto>>(Views)).Select(v => v.Name));
    }

    [Fact]
    public async Task Views_are_validated_like_list_requests()
    {
        _postgres.SkipIfUnavailable();
        var owner = Person($"views-{Guid.NewGuid():N}");

        var unknownField = await owner.PostAsync(Views, new { name = "Secret", filter = """{"==":[{"var":"passwordHash"},"x"]}""" });
        Assert.Equal(HttpStatusCode.BadRequest, unknownField.StatusCode);
        Assert.Contains("filter", await unknownField.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var notJson = await owner.PostAsync(Views, new { name = "Broken", filter = "{" });
        Assert.Equal(HttpStatusCode.BadRequest, notJson.StatusCode);

        var noName = await owner.PostAsync(Views, new { name = " ", filter = OpenFilter, search = new string('a', 201) });
        Assert.Equal(HttpStatusCode.BadRequest, noName.StatusCode);
        var body = await noName.Content.ReadAsStringAsync(Ct);
        Assert.Contains("\"name\"", body, StringComparison.Ordinal);
        Assert.Contains("\"search\"", body, StringComparison.Ordinal);

        // A search the list would refuse can't be saved either.
        var badSearch = await owner.PostAsync(Views, new { name = "Search", filter = OpenFilter, search = "priority:high" });
        Assert.Equal(HttpStatusCode.BadRequest, badSearch.StatusCode);
        Assert.Contains("\"search\"", await badSearch.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        await CreateAsync(owner, "Search", search: "priority:1 assignee:me watcher:me printer");
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsync(Views, new { name = "Watched", filter = OpenFilter, search = "watcher:ada" })).StatusCode);

        // Relative dates are resolved when the view runs.
        var stale = await CreateAsync(owner, "Stale", """{"<":[{"var":"updatedAt"},{"ago":[3,"days"]}]}""");
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/v1/work-items?filter={Uri.EscapeDataString(stale.Filter)}")).StatusCode);

        // How the list is laid out is checked too, and comes back as saved.
        var badLayout = await (await owner.PostAsync(Views, new { name = "Layout", filter = OpenFilter, sort = "-description", groupBy = "title" })).Content.ReadAsStringAsync(Ct);
        Assert.Contains("\"sort\"", badLayout, StringComparison.Ordinal);
        Assert.Contains("\"groupBy\"", badLayout, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Created, (await owner.PostAsync(Views, new { name = "Layout", filter = OpenFilter, sort = "-priority", groupBy = "status" })).StatusCode);
        var layout = Assert.Single(await owner.GetJsonAsync<List<SavedViewDto>>(Views), v => v.Name == "Layout");
        Assert.Equal(("-priority", "status"), (layout.Sort, layout.GroupBy));

        Assert.Null(layout.Columns);

        // A view can have columns of its own.
        var badColumns = await (await owner.PostAsync(Views, new { name = "Columns", filter = OpenFilter, columns = Keys("title", "title") })).Content.ReadAsStringAsync(Ct);
        Assert.Contains("\"columns\"", badColumns, StringComparison.Ordinal);
        var withColumns = await owner.PutAsync($"{Views}/{layout.Id}", new { name = "Layout", filter = OpenFilter, columns = Keys("number", "ext.site") });
        Assert.Equal(HttpStatusCode.OK, withColumns.StatusCode);
        Assert.Equal(["number", "ext.site"], Assert.Single(await owner.GetJsonAsync<List<SavedViewDto>>(Views), v => v.Name == "Layout").Columns!);

        await CreateAsync(owner, "Mine");
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(Views, new { name = "Mine", filter = OpenFilter })).StatusCode);
    }

    [Fact]
    public async Task Each_person_can_save_a_bounded_number_of_views()
    {
        _postgres.SkipIfUnavailable();
        var owner = Person($"views-{Guid.NewGuid():N}");
        for (var i = 0; i < 50; i++)
        {
            await CreateAsync(owner, $"View {i:D2}");
        }

        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(Views, new { name = "One too many", filter = OpenFilter })).StatusCode);
    }

    [Fact]
    public async Task Each_person_chooses_their_own_list_columns()
    {
        _postgres.SkipIfUnavailable();
        const string columns = "/api/v1/me/list-columns";
        var one = Person($"columns-{Guid.NewGuid():N}");
        var other = Person($"columns-{Guid.NewGuid():N}");

        Assert.Equal((null, null), Own(await one.GetJsonAsync<MyListColumnsDto>(columns)));
        Assert.Equal(HttpStatusCode.OK, (await one.PutAsync($"{columns}/WorkItems", new { columns = Keys("number", "title") })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await one.PutAsync($"{columns}/WorkItems", new { columns = Keys("number", "ext.site", "title") })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await one.PutAsync($"{columns}/ConfigurationItems", new { columns = Keys("name") })).StatusCode);

        var mine = await one.GetJsonAsync<MyListColumnsDto>(columns);
        Assert.Equal(["number", "ext.site", "title"], mine.WorkItems!);
        Assert.Equal(["name"], mine.ConfigurationItems!);
        Assert.Equal((null, null), Own(await other.GetJsonAsync<MyListColumnsDto>(columns)));

        // None goes back to the default ones, for that list only.
        Assert.Equal(HttpStatusCode.OK, (await one.PutAsync($"{columns}/WorkItems", new { columns = Array.Empty<string>() })).StatusCode);
        var reset = await one.GetJsonAsync<MyListColumnsDto>(columns);
        Assert.Null(reset.WorkItems);
        Assert.NotNull(reset.ConfigurationItems);

        foreach (var bad in new string[][] { ["title", "title"], ["a,b"], [""], [new string('a', 101)], [.. Enumerable.Range(0, 31).Select(i => $"c{i}")] })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await one.PutAsync($"{columns}/WorkItems", new { columns = bad })).StatusCode);
        }

        // A list is a name or a number in the address, and neither may be made up.
        foreach (var list in new[] { "Everything", "7", "-5", "2147483647" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await one.PutAsync($"{columns}/{list}", new { columns = Keys("title") })).StatusCode);
        }
    }

    private static (IReadOnlyList<string>?, IReadOnlyList<string>?) Own(MyListColumnsDto columns) => (columns.WorkItems, columns.ConfigurationItems);

    [Fact]
    public async Task Administrators_choose_the_columns_of_people_who_chose_none()
    {
        _postgres.SkipIfUnavailable();
        const string mine = "/api/v1/me/list-columns";
        const string defaults = "/api/v1/list-columns";
        var admin = new ApiClient(_http!, "columns-admin", "itsm-config-admins");
        var person = Person($"columns-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.OK, (await person.PutAsync($"{mine}/ConfigurationItems", new { columns = Keys("name") })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await person.PutAsync($"{defaults}/WorkItems", new { columns = Keys("title") })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync($"{defaults}/WorkItems", new { columns = Keys("number", "title") })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync($"{defaults}/WorkItems", new { columns = Keys("number", "ext.site") })).StatusCode);

        // Told apart from the person's own, which keep winning.
        var seen = await person.GetJsonAsync<MyListColumnsDto>(mine);
        Assert.Null(seen.WorkItems);
        Assert.Equal(["name"], seen.ConfigurationItems!);
        Assert.Equal(["number", "ext.site"], seen.Defaults.WorkItems!);
        Assert.Null(seen.Defaults.ConfigurationItems);

        var audit = await (await new ApiClient(_http!, IntegrationFactory.RootSubject).GetAsync("/api/v1/audit?entityType=people.list_columns")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("number,ext.site", audit, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync($"{defaults}/WorkItems", new { columns = Keys("title", "title") })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync($"{defaults}/7", new { columns = Keys("title") })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync($"{defaults}/WorkItems", new { columns = (string[]?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync($"{defaults}/WorkItems", new { columns = (string[]?)null })).StatusCode);
        Assert.Null((await person.GetJsonAsync<MyListColumnsDto>(mine)).Defaults.WorkItems);
    }
}
