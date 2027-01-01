using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.Settings.Application;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Rating how a resolved ticket was handled: who may, when, and who sees it.</summary>
public sealed class SurveyTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string WorkItems = "/api/v1/work-items";
    private readonly PostgresFixture _postgres;
    private readonly HttpClient? _http;

    public SurveyTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _http = postgres.ConnectionString is null ? null : postgres.Host.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Alice => new(_http!, "survey-alice");

    private ApiClient Bob => new(_http!, "survey-bob");

    private ApiClient DeskManager => new(_http!, "survey-desk", "itsm-desk-managers");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private static async Task<WorkItemDto> RaiseAsync(ApiClient requester, string typeKey = "incident") =>
        await ReadAsync<WorkItemDto>(await requester.PostAsync(WorkItems, new { typeKey, title = "Screen flickers" }), HttpStatusCode.Created);

    private async Task PatchAsync(Guid id, object change)
    {
        var current = await DeskManager.GetAsync($"{WorkItems}/{id}");
        await ReadAsync<WorkItemDto>(await DeskManager.PatchAsync($"{WorkItems}/{id}", JsonSerializer.Serialize(change), current.Headers.ETag!.Tag));
    }

    private Task ResolveAsync(Guid id, string code = "solved_permanently") => PatchAsync(id, new { status = "resolved", resolutionCode = code });

    private static string Survey(Guid id) => $"{WorkItems}/{id}/survey";

    [Fact]
    public async Task Requesters_rate_resolved_tickets_and_can_change_their_mind()
    {
        _postgres.SkipIfUnavailable();
        var item = await RaiseAsync(Alice);
        Assert.Equal(new SurveyDto(false, null, null), await Alice.GetJsonAsync<SurveyDto>(Survey(item.Id)));
        Assert.Equal(HttpStatusCode.Conflict, (await Alice.PutAsync(Survey(item.Id), new { score = 5 })).StatusCode);

        await ResolveAsync(item.Id);
        var asked = await Alice.GetJsonAsync<SurveyDto>(Survey(item.Id));
        Assert.True(asked.CanAnswer);
        Assert.NotNull(asked.AnswerUntil);
        Assert.False((await DeskManager.GetJsonAsync<SurveyDto>(Survey(item.Id))).CanAnswer);

        Assert.Equal((2, "Took a week"), Given(await ReadAsync<SurveyDto>(await Alice.PutAsync(Survey(item.Id), new { score = 2, comment = "  Took a week " }))));
        Assert.Equal((4, null), Given(await ReadAsync<SurveyDto>(await Alice.PutAsync(Survey(item.Id), new { score = 4, comment = " " }))));
        Assert.Equal((4, null), Given(await DeskManager.GetJsonAsync<SurveyDto>(Survey(item.Id))));

        // Reopened, it isn't done yet; the rating stays.
        await PatchAsync(item.Id, new { status = "in_progress" });
        var reopened = await Alice.GetJsonAsync<SurveyDto>(Survey(item.Id));
        Assert.False(reopened.CanAnswer);
        Assert.Equal((4, null), Given(reopened));

        static (int, string?) Given(SurveyDto survey) => (survey.Answer!.Score, survey.Answer.Comment);
    }

    [Fact]
    public async Task Only_the_requester_rates_and_only_staff_see_it()
    {
        _postgres.SkipIfUnavailable();
        var item = await ReadAsync<WorkItemDto>(
            await Alice.PostAsync(WorkItems, new { typeKey = "service_request", title = "A laptop for Bob", requestedForId = await Bob.PersonIdAsync() }),
            HttpStatusCode.Created);
        await ResolveAsync(item.Id, "fulfilled");
        await ReadAsync<SurveyDto>(await Alice.PutAsync(Survey(item.Id), new { score = 1, comment = "Wrong laptop" }));

        // Bob can open the request but not see what Alice thinks of it, nor speak for them.
        Assert.Equal(new SurveyDto(false, null, null), await Bob.GetJsonAsync<SurveyDto>(Survey(item.Id)));
        Assert.Equal(HttpStatusCode.Forbidden, (await Bob.PutAsync(Survey(item.Id), new { score = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await DeskManager.PutAsync(Survey(item.Id), new { score = 5 })).StatusCode);
        var stranger = new ApiClient(_http!, "survey-stranger");
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(Survey(item.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutAsync(Survey(item.Id), new { score = 5 })).StatusCode);

        foreach (var wrong in new object[] { new { score = 0 }, new { score = 6 }, new { score = 3, comment = new string('x', 2_001) }, new { score = 3, comment = "a\0b" } })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Alice.PutAsync(Survey(item.Id), wrong)).StatusCode);
        }
    }

    [Fact]
    public async Task Ratings_can_be_turned_off()
    {
        _postgres.SkipIfUnavailable();
        const string setting = "/api/v1/settings/surveys.days_to_answer";
        var root = new ApiClient(_http!, IntegrationFactory.RootSubject);
        var item = await RaiseAsync(Alice);
        await ResolveAsync(item.Id);

        var on = await root.GetJsonAsync<SystemSettingDto>(setting);
        var off = await ReadAsync<SystemSettingDto>(await root.SendIfMatchAsync(HttpMethod.Put, setting, new { value = 0 }, on.Etag));
        try
        {
            Assert.False((await Alice.GetJsonAsync<SurveyDto>(Survey(item.Id))).CanAnswer);
            Assert.Equal(HttpStatusCode.Conflict, (await Alice.PutAsync(Survey(item.Id), new { score = 5 })).StatusCode);
        }
        finally
        {
            await root.SendIfMatchAsync(HttpMethod.Put, setting, new { value = on.Value }, off.Etag);
        }
    }

    [Fact]
    public async Task Team_leads_see_results_of_their_groups_only()
    {
        _postgres.SkipIfUnavailable();
        var root = new ApiClient(_http!, IntegrationFactory.RootSubject);
        var key = $"sur-{Guid.NewGuid():N}"[..12];
        var group = await ReadAsync<System.Text.Json.Nodes.JsonObject>(await root.PostAsync("/api/v1/groups", new { key, name = key, externalId = $"idp-{key}" }), HttpStatusCode.Created);
        var lead = new ApiClient(_http!, $"lead-{key}", $"itsm-team-leads,idp-{key}");
        var ours = await RaiseAsync(Alice);
        var theirs = await RaiseAsync(Alice);
        await PatchAsync(ours.Id, new { assignmentGroupId = group["id"]!.GetValue<Guid>() });
        foreach (var (item, score) in new[] { (ours, 2), (theirs, 5) })
        {
            await ResolveAsync(item.Id);
            await ReadAsync<SurveyDto>(await Alice.PutAsync(Survey(item.Id), new { score, comment = "As expected" }));
        }

        var result = Assert.Single(await lead.GetJsonAsync<List<SurveyResultDto>>("/api/v1/reports/satisfaction"));
        Assert.Equal((ours.Id, ours.Number, 2, "As expected"), (result.WorkItemId, result.Number, result.Score, result.Comment));
        Assert.Empty(await lead.GetJsonAsync<List<SurveyResultDto>>("/api/v1/reports/satisfaction?maxScore=1"));
        Assert.Empty(await lead.GetJsonAsync<List<SurveyResultDto>>("/api/v1/reports/satisfaction?coreType=problem"));
        Assert.Contains(await DeskManager.GetJsonAsync<List<SurveyResultDto>>("/api/v1/reports/satisfaction"), r => r.WorkItemId == theirs.Id);

        var report = (await lead.GetJsonAsync<WorkItemReport>("/api/v1/reports/work-items")).Satisfaction;
        Assert.Equal((1, 2.0), (report.Answers, report.Average));
        Assert.Equal([0, 1, 0, 0, 0], report.Scores.Select(s => s.Count));

        Assert.Equal(HttpStatusCode.BadRequest, (await lead.GetAsync("/api/v1/reports/satisfaction?days=91")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.GetAsync("/api/v1/reports/satisfaction?maxScore=6")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Alice.GetAsync("/api/v1/reports/satisfaction")).StatusCode);
    }
}
