using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Noetrum.Host.ReportFiles;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Saved reports and dashboards as a file: what an export holds, and that an import adds them as the caller's own.</summary>
public sealed class ReportFileTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Reports = "/api/v1/saved-reports";
    private const string Dashboards = "/api/v1/dashboards";
    private const string Import = $"{Reports}/import";
    private static readonly string[] LeadRole = ["team_lead"];
    private static readonly string[] MixedRoles = ["team_lead", "gone_role"];
    private static readonly string[] GoneRole = ["gone_role"];
    private static readonly ReportDefinition All = new(ReportMeasure.Tickets, "true", 30, ReportDate.Created, "priority", null, null, ReportForm.Bars);

    private readonly PostgresFixture _postgres;
    private readonly HttpClient? _http;

    public ReportFileTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _http = postgres.ConnectionString is null ? null : postgres.Host.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    /// <summary>Someone new, so what earlier tests imported isn't theirs.</summary>
    private ApiClient Manager() => new(_http!, $"rfile-{Guid.NewGuid():N}", "itsm-desk-managers");

    private ApiClient Lead() => new(_http!, $"rfile-{Guid.NewGuid():N}", "itsm-team-leads");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private static ReportSharingDto Shared(ReportAudience audience, params string[] roles) => new(audience, roles);

    private static ReportFileReport Report(string key, string name, ReportDefinition? definition = null, ReportSharingDto? sharing = null) => new(key, name, null, definition ?? All, sharing);

    private static ReportFile File(ReportFileReport[] reports, params ReportFileDashboard[] dashboards) => new(1, reports, dashboards);

    private static string About(string field, string value) => new JsonObject { ["=="] = new JsonArray(new JsonObject { ["var"] = field }, value) }.ToJsonString();

    private static async Task<SavedReportDto> SaveAsync(ApiClient by, string name, ReportSharingDto sharing, string filter = "true") =>
        await ReadAsync<SavedReportDto>(await by.PostAsync(Reports, new SaveReportRequest(name, All with { Filter = filter }, null, sharing)), HttpStatusCode.Created);

    [Fact]
    public async Task An_export_holds_what_is_shared_widely_enough_and_only_what_the_caller_sees()
    {
        _postgres.SkipIfUnavailable();
        var (manager, other, tag) = (Manager(), Manager(), $"{Guid.NewGuid():N}");
        var open = await SaveAsync(manager, $"open {tag}", Shared(ReportAudience.Everyone));
        var some = await SaveAsync(manager, $"some {tag}", Shared(ReportAudience.Roles, LeadRole));
        var mine = await SaveAsync(manager, $"mine {tag}", Shared(ReportAudience.Private));
        await SaveAsync(other, $"theirs {tag}", Shared(ReportAudience.Private));
        DashboardTile[] tiles = [new(mine.Id, true), new(some.Id, false), new(open.Id, true)];
        await ReadAsync<DashboardDto>(await manager.PostAsync(Dashboards, new SaveDashboardRequest($"board {tag}", tiles, "Mondays", Shared(ReportAudience.Everyone))), HttpStatusCode.Created);

        async Task<(List<string> Reports, ReportFileDashboard Board, string Text)> ExportAsync(ApiClient by, string query)
        {
            var response = await by.GetAsync($"{Reports}/export{query}");
            var text = await response.Content.ReadAsStringAsync(Ct);
            var file = await ReadAsync<ReportFile>(response);
            var board = Assert.Single(file.Dashboards!, d => d.Name == $"board {tag}");
            Assert.All(board.Tiles!, t => Assert.Contains(file.Reports!, r => r.Key == t.Report));
            return ([.. file.Reports!.Where(r => r.Name.EndsWith(tag, StringComparison.Ordinal)).Select(r => r.Name.Split(' ')[0]).Order(StringComparer.Ordinal)], board, text);
        }

        var everyone = await ExportAsync(manager, "");
        Assert.Equal(["open"], everyone.Reports);
        Assert.Equal((1, 2), (everyone.Board.Tiles!.Count, everyone.Board.MissingReports));
        Assert.Equal(["open", "some"], (await ExportAsync(manager, "?level=Roles")).Reports);
        var all = await ExportAsync(manager, "?level=All");
        Assert.Equal(["mine", "open", "some"], all.Reports);
        Assert.Equal([true, false, true], all.Board.Tiles!.Select(t => t.IsWide));
        Assert.Equal((0, "Mondays"), (all.Board.MissingReports, all.Board.Description));
        Assert.DoesNotContain(mine.Id.ToString(), all.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(mine.Owner.Id.ToString(), all.Text, StringComparison.OrdinalIgnoreCase);

        // An auditor sees neither what's private nor what's for other roles.
        var auditor = new ApiClient(_http!, $"rfile-{tag}", "itsm-auditors");
        Assert.Equal(["open"], (await ExportAsync(auditor, "?level=All")).Reports);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.GetAsync($"{Reports}/export?level=9")).StatusCode);
    }

    [Fact]
    public async Task An_import_adds_private_copies_once_and_a_dry_run_adds_nothing()
    {
        _postgres.SkipIfUnavailable();
        var manager = Manager();
        var file = File(
            [Report("a", "First", sharing: Shared(ReportAudience.Everyone)), Report("b", "Second")],
            new ReportFileDashboard("d", "Both", null, [new("b", true), new("a", false)], Shared(ReportAudience.Everyone), 1));

        var check = await ReadAsync<ReportImportResult>(await manager.PostAsync($"{Import}?dryRun=true", file));
        Assert.Equal((false, true), (check.Applied, check.DryRun));
        Assert.All(check.Items, i => Assert.Equal((PackageOutcome.Created, ReportAudience.Private), (i.Outcome, i.Sharing.Audience)));
        Assert.Contains("aren't in the file: 1", Assert.Single(check.Items[2].Messages), StringComparison.Ordinal);
        Assert.DoesNotContain(await manager.GetJsonAsync<List<SavedReportDto>>(Reports), r => r.IsMine);

        Assert.True((await ReadAsync<ReportImportResult>(await manager.PostAsync(Import, file))).Applied);
        var board = Assert.Single(await manager.GetJsonAsync<List<DashboardDto>>(Dashboards), d => d.IsMine);
        Assert.Equal([("Second", true), ("First", false)], board.Tiles.Select(t => (t.Report!.Name, t.IsWide)));
        Assert.Equal(ReportAudience.Private, board.Sharing.Audience);

        // The same again changes nothing; one that differs is added beside the other, never over it.
        var again = await ReadAsync<ReportImportResult>(await manager.PostAsync(Import, file));
        Assert.All(again.Items, i => Assert.Equal(PackageOutcome.Unchanged, i.Outcome));
        await ReadAsync<ReportImportResult>(await manager.PostAsync(Import, File([Report("a", "First", All with { Days = 7 })])));
        Assert.Equal([7, 30], (await manager.GetJsonAsync<List<SavedReportDto>>(Reports)).Where(r => r.IsMine && r.Name == "First").Select(r => r.Definition.Days ?? 0).Order());
    }

    [Fact]
    public async Task Sharing_as_the_file_says_needs_permission_and_never_widens_to_everyone()
    {
        _postgres.SkipIfUnavailable();
        var file = File([
            Report("open", "Open", sharing: Shared(ReportAudience.Everyone)),
            Report("mixed", "Mixed", sharing: Shared(ReportAudience.Roles, MixedRoles)),
            Report("gone", "Gone", sharing: Shared(ReportAudience.Roles, GoneRole)),
            Report("none", "None", sharing: Shared(ReportAudience.Roles))]);

        var lead = Lead();
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsync($"{Import}?sharing=AsFile", file)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsync($"{Import}?sharing=AsFile&dryRun=true", file)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsync($"{Import}?sharing=7", file)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await new ApiClient(_http!, "rfile-agent", "itsm-agents").PostAsync(Import, file)).StatusCode);
        Assert.True((await ReadAsync<ReportImportResult>(await lead.PostAsync(Import, file))).Applied);

        var manager = Manager();
        var result = await ReadAsync<ReportImportResult>(await manager.PostAsync($"{Import}?sharing=AsFile", file));
        Assert.Contains("gone_role", Assert.Single(result.Items[1].Messages), StringComparison.Ordinal);
        var mine = (await manager.GetJsonAsync<List<SavedReportDto>>(Reports)).Where(r => r.IsMine).ToDictionary(r => r.Name, r => r.Sharing);
        Assert.Equal(ReportAudience.Everyone, mine["Open"].Audience);
        Assert.Equal((ReportAudience.Roles, "team_lead"), (mine["Mixed"].Audience, Assert.Single(mine["Mixed"].Roles)));
        Assert.Equal((ReportAudience.Private, ReportAudience.Private), (mine["Gone"].Audience, mine["None"].Audience));
    }

    [Fact]
    public async Task One_refused_entry_stops_the_whole_import()
    {
        _postgres.SkipIfUnavailable();
        var manager = Manager();
        var file = File(
            [Report("good", "Good"), Report("bad", "Bad", All with { Filter = """{"nope":[]}""" }), Report("twice", "Twice", All with { Filter = """{"==":[1,1],"==":[1,2]}""" }), Report("blank", " ")],
            new ReportFileDashboard("d", "Board", null, [new("good", false), new("bad", false)], null));
        var refused = await ReadAsync<ReportImportResult>(await manager.PostAsync(Import, file), HttpStatusCode.UnprocessableEntity);
        Assert.False(refused.Applied);
        Assert.Equal((PackageOutcome.Created, PackageOutcome.Invalid), (refused.Items[0].Outcome, refused.Items[1].Outcome));
        Assert.Equal((PackageOutcome.Invalid, PackageOutcome.Created), (refused.Items[3].Outcome, refused.Items[4].Outcome));
        Assert.Contains("can't be imported: 1", Assert.Single(refused.Items[4].Messages), StringComparison.Ordinal);
        Assert.DoesNotContain(await manager.GetJsonAsync<List<SavedReportDto>>(Reports), r => r.IsMine);

        foreach (var malformed in new[]
        {
            file with { FormatVersion = 2 },
            File([Report("a", "A"), Report("a", "B")]),
            File([Report("", "A")]),
            File([], new ReportFileDashboard("d", "Board", null, [new("elsewhere", false)], null)),
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsync(Import, malformed)).StatusCode);
        }
    }

    [Fact]
    public async Task Conditions_name_teams_and_people_so_they_work_elsewhere()
    {
        _postgres.SkipIfUnavailable();
        var key = $"rfile-{Guid.NewGuid():N}"[..14];
        var team = (await ReadAsync<JsonObject>(await Root.PostAsync("/api/v1/groups", new { key, name = key }), HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        var manager = Manager();
        await SaveAsync(manager, key, Shared(ReportAudience.Private), About("assignmentGroupId", team.ToString()));
        var exported = await manager.GetJsonAsync<ReportFile>($"{Reports}/export?level=All");
        var report = Assert.Single(exported.Reports!, r => r.Name == key);
        Assert.Contains($"@group:{key}", report.Definition!.Filter, StringComparison.Ordinal);

        // It means the same here, so the owner has it already, and someone else gets this environment's id.
        var file = File([report]);
        Assert.Equal(PackageOutcome.Unchanged, Assert.Single((await ReadAsync<ReportImportResult>(await manager.PostAsync(Import, file))).Items).Outcome);
        var lead = Lead();
        await ReadAsync<ReportImportResult>(await lead.PostAsync(Import, file));
        Assert.Contains(team.ToString(), Assert.Single(await lead.GetJsonAsync<List<SavedReportDto>>(Reports), r => r.IsMine).Definition.Filter, StringComparison.Ordinal);

        async Task<ReportImportItem> CheckAsync(ApiClient by, string filter) =>
            Assert.Single((await ReadAsync<ReportImportResult>(await by.PostAsync($"{Import}?dryRun=true", File([Report("r", "R", All with { Filter = filter })])))).Items);
        var unknown = await CheckAsync(lead, About("assignmentGroupId", "@group:no-such-team"));
        Assert.Equal(PackageOutcome.Invalid, unknown.Outcome);
        Assert.Contains("no-such-team", Assert.Single(unknown.Messages), StringComparison.Ordinal);
        Assert.Contains("by id", Assert.Single((await CheckAsync(lead, About("assignmentGroupId", team.ToString()))).Messages), StringComparison.Ordinal);

        // An import doesn't tell people without people.manage whether an address is known here, however it's written.
        foreach (var filter in new[] { About("assigneeId", "@person:someone@example.com"), About("assigneeId", "@person:someone@example.com").Replace("@person", "\\u0040person", StringComparison.Ordinal) })
        {
            Assert.Contains("people.manage", Assert.Single((await CheckAsync(lead, filter)).Messages), StringComparison.Ordinal);
            Assert.Contains("someone@example.com", Assert.Single((await CheckAsync(Root, filter)).Messages), StringComparison.Ordinal);
        }
    }
}
