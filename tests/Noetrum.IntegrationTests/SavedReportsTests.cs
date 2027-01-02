using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Reports and dashboards people put together: their figures, and who sees what.</summary>
public sealed class SavedReportsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Reports = "/api/v1/saved-reports";
    private const string Dashboards = "/api/v1/dashboards";
    private const string WorkItems = "/api/v1/work-items";
    private static readonly string[] LeadRole = ["team_lead"];
    private static readonly string[] AuditorRole = ["auditor"];

    private readonly PostgresFixture _postgres;
    private readonly HttpClient? _http;

    public SavedReportsTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _http = postgres.ConnectionString is null ? null : postgres.Host.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient Manager => new(_http!, "sreport-desk", "itsm-desk-managers");

    private ApiClient Agent => new(_http!, "sreport-agent", "itsm-agents");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private sealed record Team(Guid Id, string Key, ApiClient Lead);

    private async Task<Team> TeamAsync()
    {
        var key = $"srep-{Guid.NewGuid():N}"[..13];
        var id = (await ReadAsync<JsonObject>(await Root.PostAsync("/api/v1/groups", new { key, name = key, externalId = $"idp-{key}" }), HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        return new Team(id, key, new ApiClient(_http!, $"lead-{key}", $"itsm-team-leads,idp-{key}"));
    }

    private async Task<WorkItemDto> RaiseAsync(string title, Guid? team, int priority, string type = "incident") =>
        await ReadAsync<WorkItemDto>(await Manager.PostAsync(WorkItems, new { typeKey = type, title, priority, assignmentGroupId = team }), HttpStatusCode.Created);

    private async Task ResolveAsync(Guid id) =>
        await ReadAsync<WorkItemDto>(await Manager.PatchAsync(
            $"{WorkItems}/{id}", """{"status":"resolved","resolutionCode":"solved_permanently"}""", (await Manager.GetAsync($"{WorkItems}/{id}")).Headers.ETag!.Tag));

    private static string Titled(string title) => new JsonObject { ["=="] = new JsonArray(new JsonObject { ["var"] = "title" }, title) }.ToJsonString();

    private static ReportDefinition Count(string filter, string? by = null, ReportInterval? interval = null, int? days = null, string? split = null, ReportDate on = ReportDate.Created) =>
        new(ReportMeasure.Tickets, filter, days, on, by, interval, split, by is null && interval is null ? ReportForm.Number : ReportForm.Bars);

    private static async Task<ReportFigures> RunAsync(ApiClient by, ReportDefinition report) => await ReadAsync<ReportFigures>(await by.PostAsync($"{Reports}/preview", report));

    private static object Save(string name, object definition, string audience = "Private", string[]? roles = null) =>
        new { name, definition, sharing = new { audience, roles = roles ?? [] } };

    [Fact]
    public async Task Counts_tickets_by_field_over_time_and_split_within_the_readers_access()
    {
        _postgres.SkipIfUnavailable();
        var (ours, theirs) = (await TeamAsync(), await TeamAsync());
        var title = $"Report {Guid.NewGuid():N}";
        var resolved = await RaiseAsync(title, ours.Id, 1);
        await RaiseAsync(title, ours.Id, 1);
        await RaiseAsync(title, ours.Id, 3, "problem");
        await RaiseAsync(title, theirs.Id, 3);
        await RaiseAsync(title, null, 3);
        await ResolveAsync(resolved.Id);
        var filter = Titled(title);

        Assert.Equal(5, (await RunAsync(Manager, Count(filter))).Total);
        Assert.Equal(3, (await RunAsync(ours.Lead, Count(filter))).Total);
        Assert.Equal(1, (await RunAsync(ours.Lead, Count(filter, on: ReportDate.Resolved, days: 7))).Total);

        var byPriority = await RunAsync(Manager, Count(filter, "priority", split: "assignmentGroupId"));
        Assert.Equal(["P1", "P3"], byPriority.Categories.Select(c => c.Label));
        Assert.Equal(["No group", .. new[] { ours.Key, theirs.Key }.Order(StringComparer.OrdinalIgnoreCase)], byPriority.Series.Select(s => s.Label));
        Assert.Equal([2, 1], byPriority.Series.Single(s => s.Key == ours.Id.ToString()).Values);
        Assert.Equal([0, 1], byPriority.Series.Single(s => s.Key == null).Values);

        // A bar leads to the tickets it counts.
        var listed = await Manager.GetJsonAsync<WorkItemPage>($"{WorkItems}?filter={Uri.EscapeDataString(byPriority.Categories[0].Filter!)}");
        Assert.Equal(2, listed.Items.Count);

        foreach (var (interval, days, atLeast) in new[] { (ReportInterval.Day, 7, 7), (ReportInterval.Week, 28, 4), (ReportInterval.Month, 90, 3) })
        {
            var overTime = await RunAsync(Manager, Count(filter, interval: interval, days: days, split: "typeKey"));
            Assert.InRange(overTime.Categories.Count, atLeast, atLeast + 1);
            Assert.Equal(["Incident", "Problem"], overTime.Series.Select(s => s.Label));
            Assert.Equal((4, 1), (overTime.Series[0].Values[^1], overTime.Series[1].Values[^1]));
            Assert.Equal(overTime.From?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), overTime.Categories[0].Key);
        }
    }

    [Fact]
    public async Task Averages_and_time_cover_only_what_has_them()
    {
        _postgres.SkipIfUnavailable();
        var (ours, theirs) = (await TeamAsync(), await TeamAsync());
        var title = $"Report {Guid.NewGuid():N}";
        var done = await RaiseAsync(title, ours.Id, 2);
        await RaiseAsync(title, theirs.Id, 2);
        await ResolveAsync(done.Id);
        await ReadAsync<WorkItemTimeDto>(await Manager.PostAsync($"{WorkItems}/{done.Id}/time", new { minutes = 90 }));
        ReportDefinition Of(ReportMeasure measure, string? by = null, ReportInterval? interval = null) =>
            new(measure, Titled(title), 14, ReportDate.Created, by, interval, null, by is null && interval is null ? ReportForm.Number : ReportForm.Bars);

        Assert.InRange((await RunAsync(Manager, Of(ReportMeasure.HoursToResolve))).Total!.Value, 0, 1);
        var hours = await RunAsync(Manager, Of(ReportMeasure.HoursToResolve, "assignmentGroupId"));
        Assert.Equal(ours.Id.ToString(), Assert.Single(hours.Categories).Key);
        hours = await RunAsync(Manager, Of(ReportMeasure.HoursToResolve, interval: ReportInterval.Day));
        Assert.Null(hours.Series[0].Values[0]);
        Assert.NotNull(hours.Series[0].Values[^1]);

        var time = await RunAsync(Manager, Of(ReportMeasure.TimeSpent, "assignmentGroupId"));
        Assert.Equal((90, ours.Key, 90), (time.Total, Assert.Single(time.Categories).Label, time.Series[0].Values[0]));
        Assert.Equal(90, (await RunAsync(Manager, Of(ReportMeasure.TimeSpent, interval: ReportInterval.Week))).Series[0].Values.Sum());
        Assert.Equal("Incident", Assert.Single((await RunAsync(Manager, Of(ReportMeasure.TimeSpent, "typeKey"))).Categories).Label);

        Assert.Null((await RunAsync(Manager, Of(ReportMeasure.Rating))).Total);
        await ReadAsync<JsonObject>(await Manager.PutAsync($"{WorkItems}/{done.Id}/survey", new { score = 4 }));
        Assert.Equal(4, (await RunAsync(Manager, Of(ReportMeasure.Rating))).Total);
        Assert.Equal([4], (await RunAsync(Manager, Of(ReportMeasure.Rating, "priority"))).Series[0].Values);
        var rated = (await RunAsync(Manager, Of(ReportMeasure.Rating, interval: ReportInterval.Day))).Series[0].Values;
        Assert.Equal((null, 4), (rated[0], rated[^1]));
    }

    [Fact]
    public async Task Reports_that_make_no_sense_or_rate_one_person_are_refused()
    {
        _postgres.SkipIfUnavailable();
        var assignee = """{"==":[{"var":"assigneeId"},null]}""";
        var fine = Count("true", "priority");
        foreach (var (bad, field) in new (ReportDefinition, string)[]
        {
            (fine with { Filter = "{\"nope\":[]}" }, "definition.filter"),
            (fine with { GroupBy = "title" }, "definition.groupBy"),
            (fine with { Form = ReportForm.Number }, "definition.form"),
            (fine with { Form = ReportForm.Lines }, "definition.form"),
            (fine with { GroupBy = null }, "definition.form"),
            (Count("true", interval: ReportInterval.Week, days: 30) with { Form = ReportForm.Columns }, "definition.form"),
            (Count("true", interval: ReportInterval.Week, days: 30) with { Form = ReportForm.Pie }, "definition.form"),
            (fine with { Form = ReportForm.Pie, SplitBy = "typeKey" }, "definition.form"),
            (fine with { Form = ReportForm.Pie, Measure = ReportMeasure.Rating }, "definition.form"),
            (fine with { SplitBy = "priority" }, "definition.splitBy"),
            (fine with { Days = 0 }, "definition.days"),
            (Count("true", interval: ReportInterval.Day), "definition.days"),
            (Count("true", interval: ReportInterval.Day, days: 200), "definition.interval"),
            (fine with { Measure = ReportMeasure.HoursToResolve, GroupBy = "assigneeId" }, "definition.groupBy"),
            (fine with { Measure = ReportMeasure.Rating, Filter = assignee }, "definition.filter"),
            (fine with { Measure = ReportMeasure.TimeSpent, GroupBy = "typeKey", Filter = $$"""{"and":[{{assignee}}]}""" }, "definition.filter"),
        })
        {
            var problem = await ReadAsync<JsonObject>(await Manager.PostAsync($"{Reports}/preview", bad), HttpStatusCode.BadRequest);
            Assert.True(problem["errors"]!.AsObject().ContainsKey(field), $"{bad}: {problem.ToJsonString()}");
            Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(Reports, Save("Bad", bad))).StatusCode);
        }

        await RunAsync(Manager, fine with { Filter = assignee });
        await RunAsync(Manager, fine with { Form = ReportForm.Columns, SplitBy = "typeKey" });
        await RunAsync(Manager, fine with { Form = ReportForm.Pie });
        await RunAsync(Manager, fine with { Form = ReportForm.Pie, Measure = ReportMeasure.TimeSpent, GroupBy = "typeKey" });
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync($"{Reports}/preview", fine)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.GetAsync(Reports)).StatusCode);
    }

    [Fact]
    public async Task Reports_are_private_until_shared_and_shared_ones_show_each_reader_their_own_figures()
    {
        _postgres.SkipIfUnavailable();
        var (ours, theirs) = (await TeamAsync(), await TeamAsync());
        var title = $"Report {Guid.NewGuid():N}";
        await RaiseAsync(title, ours.Id, 1);
        await RaiseAsync(title, theirs.Id, 1);
        var definition = Count(Titled(title));
        var saved = await ReadAsync<SavedReportDto>(await Manager.PostAsync(Reports, Save(title, definition)), HttpStatusCode.Created);
        Assert.Equal((true, true, ReportAudience.Private), (saved.IsMine, saved.CanEdit, saved.Sharing.Audience));

        var url = $"{Reports}/{saved.Id}";
        Assert.Equal(HttpStatusCode.NotFound, (await ours.Lead.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ours.Lead.GetAsync($"{url}/figures")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Root.GetAsync(url)).StatusCode);
        Assert.DoesNotContain(await ours.Lead.GetJsonAsync<List<SavedReportDto>>(Reports), r => r.Id == saved.Id);

        async Task<SavedReportDto> ShareAsync(ApiClient by, SavedReportDto report, string audience, string[]? roles = null) =>
            await ReadAsync<SavedReportDto>(await by.SendIfMatchAsync(HttpMethod.Put, url, Save(title, definition, audience, roles), report.Version));
        saved = await ShareAsync(Manager, saved, "Roles", AuditorRole);
        Assert.Equal(HttpStatusCode.NotFound, (await ours.Lead.GetAsync(url)).StatusCode);
        saved = await ShareAsync(Manager, saved, "Roles", LeadRole);
        Assert.Equal(1, (await ours.Lead.GetJsonAsync<ReportFigures>($"{url}/figures")).Total);
        Assert.Equal(2, (await Manager.GetJsonAsync<ReportFigures>($"{url}/figures")).Total);

        // Seeing it isn't changing it, and a team lead can't share their own.
        var seen = Assert.Single(await ours.Lead.GetJsonAsync<List<SavedReportDto>>(Reports), r => r.Id == saved.Id);
        Assert.Equal((false, false), (seen.IsMine, seen.CanEdit));
        Assert.Equal(HttpStatusCode.Forbidden, (await ours.Lead.SendIfMatchAsync(HttpMethod.Put, url, Save("Mine now", definition), seen.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ours.Lead.SendIfMatchAsync(HttpMethod.Delete, url, null, seen.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ours.Lead.PostAsync(Reports, Save("Shared", definition, "Everyone"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ours.Lead.GetAsync("/api/v1/report-roles")).StatusCode);
        Assert.Contains(await Manager.GetJsonAsync<List<RoleName>>("/api/v1/report-roles"), r => r.Key == "team_lead");
        foreach (var roles in new[] { [], new[] { "no_such_role" } })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(Reports, Save("Shared", definition, "Roles", roles))).StatusCode);
        }

        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Manager.SendIfMatchAsync(HttpMethod.Delete, url, null, "\"1\"")).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Manager.DeleteAsync(url)).StatusCode);

        // Someone else who looks after shared reports can tidy it up.
        Assert.Equal(HttpStatusCode.NoContent, (await Root.SendIfMatchAsync(HttpMethod.Delete, url, null, saved.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task A_dashboard_shows_only_the_reports_its_reader_can_see()
    {
        _postgres.SkipIfUnavailable();
        var team = await TeamAsync();
        var shared = await ReadAsync<SavedReportDto>(await Manager.PostAsync(Reports, Save("Shared one", Count("true"), "Everyone")), HttpStatusCode.Created);
        var hidden = await ReadAsync<SavedReportDto>(await Manager.PostAsync(Reports, Save("Hidden one", Count("true"))), HttpStatusCode.Created);
        object Board(string audience, params Guid[] reports) => new { name = "Board", tiles = reports.Select(r => new { reportId = r, isWide = true }), sharing = new { audience, roles = Array.Empty<string>() } };

        // Nobody can find out about a report by putting it on a dashboard.
        Assert.Equal(HttpStatusCode.BadRequest, (await team.Lead.PostAsync(Dashboards, Board("Private", hidden.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(Dashboards, Board("Private", shared.Id, shared.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Lead.PostAsync(Dashboards, Board("Everyone", shared.Id))).StatusCode);

        var board = await ReadAsync<DashboardDto>(await Manager.PostAsync(Dashboards, Board("Everyone", hidden.Id, shared.Id)), HttpStatusCode.Created);
        Assert.Equal(["Hidden one", "Shared one"], board.Tiles.Select(t => t.Report!.Name));
        var seen = await team.Lead.GetJsonAsync<DashboardDto>($"{Dashboards}/{board.Id}");
        Assert.Equal([null, "Shared one"], seen.Tiles.Select(t => t.Report?.Name));
        Assert.False(seen.CanEdit);

        // Another person who looks after shared dashboards can keep a tile they can't see.
        var kept = await ReadAsync<DashboardDto>(await Root.SendIfMatchAsync(HttpMethod.Put, $"{Dashboards}/{board.Id}", Board("Everyone", shared.Id, hidden.Id), board.Version));
        Assert.Null(kept.Tiles[1].Report);

        Assert.Equal(HttpStatusCode.NoContent, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Reports}/{shared.Id}", null, shared.Version)).StatusCode);
        Assert.Null((await Manager.GetJsonAsync<DashboardDto>($"{Dashboards}/{board.Id}")).Tiles[0].Report);
        var mine = await ReadAsync<DashboardDto>(await team.Lead.PostAsync(Dashboards, Board("Private")), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.NotFound, (await Manager.GetAsync($"{Dashboards}/{mine.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await team.Lead.SendIfMatchAsync(HttpMethod.Delete, $"{Dashboards}/{mine.Id}", null, mine.Version)).StatusCode);
    }

    [Fact]
    public async Task People_open_with_a_dashboard_of_their_choice_while_they_can_see_it()
    {
        _postgres.SkipIfUnavailable();
        const string Home = "/api/v1/me/home-page";
        var usual = new HomePageDto(HomePageKind.Default, null);
        var lead = (await TeamAsync()).Lead;
        object Board(string audience) => new { name = "Start here", sharing = new { audience, roles = Array.Empty<string>() } };
        async Task<DashboardDto> ShareAsync(DashboardDto board, string audience) =>
            await ReadAsync<DashboardDto>(await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Dashboards}/{board.Id}", Board(audience), board.Version));
        Task<HttpResponseMessage> SetAsync(HomePageKind page, Guid? dashboardId = null) => lead.PutAsync(Home, new { page, dashboardId });

        Assert.Equal(usual, await lead.GetJsonAsync<HomePageDto>(Home));
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.GetAsync(Home)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PutAsync(Home, new { page = "Overview" })).StatusCode);

        // Nobody can find out about a private dashboard by choosing it.
        var board = await ReadAsync<DashboardDto>(await Manager.PostAsync(Dashboards, Board("Private")), HttpStatusCode.Created);
        foreach (var (page, id) in new (HomePageKind, Guid?)[] { (HomePageKind.Dashboard, board.Id), (HomePageKind.Dashboard, null), (HomePageKind.Overview, board.Id) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await SetAsync(page, id)).StatusCode);
        }

        await ReadAsync<HomePageDto>(await SetAsync(HomePageKind.Overview));
        Assert.Equal(new HomePageDto(HomePageKind.Overview, null), await lead.GetJsonAsync<HomePageDto>(Home));

        board = await ShareAsync(board, "Everyone");
        var chosen = new HomePageDto(HomePageKind.Dashboard, board.Id);
        Assert.Equal(chosen, await ReadAsync<HomePageDto>(await SetAsync(HomePageKind.Dashboard, board.Id)));
        Assert.Equal(chosen, await lead.GetJsonAsync<HomePageDto>(Home));
        Assert.Equal(usual, await Manager.GetJsonAsync<HomePageDto>(Home));

        board = await ShareAsync(board, "Private");
        Assert.Equal(usual, await lead.GetJsonAsync<HomePageDto>(Home));
        board = await ShareAsync(board, "Everyone");
        Assert.Equal(chosen, await lead.GetJsonAsync<HomePageDto>(Home));

        Assert.Equal(usual, await ReadAsync<HomePageDto>(await SetAsync(HomePageKind.Default)));
        Assert.Equal(usual, await lead.GetJsonAsync<HomePageDto>(Home));

        await ReadAsync<HomePageDto>(await SetAsync(HomePageKind.Dashboard, board.Id));
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Dashboards}/{board.Id}", null, board.Version)).StatusCode);
        Assert.Equal(usual, await lead.GetJsonAsync<HomePageDto>(Home));
    }
}
