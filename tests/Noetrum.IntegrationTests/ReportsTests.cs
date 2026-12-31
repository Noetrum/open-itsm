using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

public sealed class ReportsTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Report = "/api/v1/reports/work-items";
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public ReportsTests(PostgresFixture postgres)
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

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient DeskManager => new(_http!, "report-desk", "itsm-desk-managers");

    private async Task<WorkItemDto> IncidentAsync(Guid? groupId, int priority)
    {
        var response = await DeskManager.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "Reported", priority, assignmentGroupId = groupId });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
    }

    [Fact]
    public async Task Team_leads_get_counts_over_their_groups_items_only()
    {
        _postgres.SkipIfUnavailable();
        var key = $"rep-{Guid.NewGuid():N}"[..12];
        var group = await Root.PostAsync("/api/v1/groups", new { key, name = key, externalId = $"idp-{key}" });
        Assert.Equal(HttpStatusCode.Created, group.StatusCode);
        var groupId = (await group.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<Guid>();
        var lead = new ApiClient(_http!, $"lead-{key}", $"itsm-team-leads,idp-{key}");

        await IncidentAsync(groupId, 1);
        var fixedOne = await IncidentAsync(groupId, 1);
        await IncidentAsync(groupId, 3);
        await IncidentAsync(null, 2);
        var etag = (await DeskManager.GetAsync($"/api/v1/work-items/{fixedOne.Id}")).Headers.ETag!.ToString();
        var resolved = await DeskManager.PatchAsync($"/api/v1/work-items/{fixedOne.Id}", """{"status":"resolved","resolutionCode":"solved_permanently"}""", etag);
        Assert.True(resolved.StatusCode == HttpStatusCode.OK, await resolved.Content.ReadAsStringAsync(Ct));

        var report = await lead.GetJsonAsync<WorkItemReport>($"{Report}?days=7");
        Assert.Equal(2, report.Open);
        Assert.Equal([new ReportCount("1", 1), new ReportCount("3", 1)], report.OpenByPriority);
        Assert.Equal([new ReportCount("incident", 2)], report.OpenByCoreType);
        Assert.Equal(7, report.Daily.Count);
        Assert.Equal(report.To, report.Daily[^1].Date);
        Assert.Equal((3, 1), (report.Daily.Sum(d => d.Created), report.Daily.Sum(d => d.Resolved)));
        Assert.Equal(1, report.Resolved);
        Assert.True(report.MeanHoursToResolve is >= 0 and < 1);
        Assert.Equal(["lt1d", "1to3d", "3to7d", "7to30d", "gt30d"], report.OpenByAge.Select(a => a.Key));
        Assert.Equal(2, report.OpenByAge[0].Count);
        Assert.True(report.MeanOpenAgeHours is >= 0 and < 1);
        Assert.NotNull(report.Sla);

        Assert.Equal(0, (await lead.GetJsonAsync<WorkItemReport>($"{Report}?coreType=change")).Open);
        Assert.True((await DeskManager.GetJsonAsync<WorkItemReport>(Report)).Open >= 3);
    }

    [Fact]
    public async Task Days_are_those_of_the_caller()
    {
        _postgres.SkipIfUnavailable();

        // It's the 1st in UTC and still the evening of April 30 in New York.
        var time = new FakeTimeProvider(new DateTimeOffset(2027, 5, 1, 2, 0, 0, TimeSpan.Zero));
        using var factory = IntegrationFactory.Create(_postgres.ConnectionString!).WithServices(services => services.AddSingleton<TimeProvider>(time));
        using var http = factory.CreateClient();
        var desk = new ApiClient(http, "report-desk", "itsm-desk-managers");
        Assert.Equal(HttpStatusCode.Created, (await desk.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "Late shift" })).StatusCode);

        async Task<HttpResponseMessage> GetAsync(string url, string? zone)
        {
            var response = await desk.SendHeadersAsync(HttpMethod.Get, url, null, zone is null ? [] : [("X-Time-Zone", zone)]);
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            return response;
        }

        foreach (var (zone, day, start) in new[] { ("America/New_York", new DateOnly(2027, 4, 30), "2027-04-30T22:00:00-04:00"), (null, new DateOnly(2027, 5, 1), "2027-05-01T02:00:00Z"), ("No/Such_Zone", new DateOnly(2027, 5, 1), "2027-05-01T02:00:00Z") })
        {
            var report = (await (await GetAsync($"{Report}?days=2", zone)).Content.ReadFromJsonAsync<WorkItemReport>(ApiClient.Json, Ct))!;
            Assert.Equal((day, new ReportDay(day, 1, 0)), (report.To, report.Daily[^1]));

            foreach (var (search, found) in new[] { ("created:today", 1), ($"created:{day:yyyy-MM-dd}", 1), ("created:yesterday", 0), ($"created>{day:yyyy-MM-dd}", 0) })
            {
                var page = (await (await GetAsync($"/api/v1/work-items?q={Uri.EscapeDataString($"{search} title:\"Late shift\"")}", zone)).Content.ReadFromJsonAsync<WorkItemPage>(ApiClient.Json, Ct))!;
                Assert.Equal((search, found), (search, page.Items.Count));
            }

            var export = await GetAsync($"/api/v1/work-items/export?q={Uri.EscapeDataString("title:\"Late shift\"")}", zone);
            Assert.Equal($"work-items-{day:yyyy-MM-dd}.csv", export.Content.Headers.ContentDisposition!.FileName);
            Assert.Contains(start, await export.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task An_item_created_by_a_server_whose_clock_is_ahead_is_still_counted_by_age()
    {
        _postgres.SkipIfUnavailable();
        var time = new FakeTimeProvider(new DateTimeOffset(2027, 3, 1, 12, 0, 0, TimeSpan.Zero));
        using var factory = IntegrationFactory.Create(_postgres.ConnectionString!).WithServices(services => services.AddSingleton<TimeProvider>(time));
        using var http = factory.CreateClient();
        var desk = new ApiClient(http, "report-desk", "itsm-desk-managers");
        Assert.Equal(HttpStatusCode.Created, (await desk.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = "From the future" })).StatusCode);

        var before = await desk.GetJsonAsync<WorkItemReport>(Report);
        time.AdjustTime(time.GetUtcNow().AddSeconds(-2));
        var after = await desk.GetJsonAsync<WorkItemReport>(Report);

        Assert.True(before.OpenByAge[0].Count >= 1);
        Assert.Equal(before.OpenByAge, after.OpenByAge);
        Assert.Equal(after.Open, after.OpenByAge.Sum(a => a.Count));
    }

    [Fact]
    public async Task Reports_need_reports_read_and_a_sensible_window()
    {
        _postgres.SkipIfUnavailable();
        Assert.Equal(HttpStatusCode.Forbidden, (await new ApiClient(_http!, "report-agent", "itsm-agents").GetAsync(Report)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await new ApiClient(_http!, "report-requester").GetAsync(Report)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.GetAsync($"{Report}?days=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DeskManager.GetAsync($"{Report}?days=91")).StatusCode);
    }
}
