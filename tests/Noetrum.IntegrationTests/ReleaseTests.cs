using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Releases, which group changes without giving access to them.</summary>
public sealed class ReleaseTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Releases = "/api/v1/releases";
    private readonly PostgresFixture _postgres;
    private readonly HttpClient? _http;

    public ReleaseTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _http = postgres.ConnectionString is null ? null : postgres.Host.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Manager => new(_http!, "release-manager", "itsm-desk-managers");

    private ApiClient Agent => new(_http!, "release-agent", "itsm-agents");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private async Task<Guid> TicketAsync(string typeKey) =>
        (await ReadAsync<WorkItemDto>(await Manager.PostAsync("/api/v1/work-items", new { typeKey, title = $"A {typeKey}", priority = 3 }))).Id;

    private async Task<ReleaseDto> ReleaseAsync(string name) => await ReadAsync<ReleaseDto>(await Manager.PostAsync(Releases, new { name }));

    [Fact]
    public async Task A_change_goes_out_with_one_release()
    {
        _postgres.SkipIfUnavailable();
        var (spring, summer, change) = (await ReleaseAsync("Spring"), await ReleaseAsync("Summer"), await TicketAsync("change"));

        // Adding it again changes nothing.
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.PutAsync($"{Releases}/{spring.Id}/changes/{change}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.PutAsync($"{Releases}/{spring.Id}/changes/{change}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Manager.PutAsync($"{Releases}/{summer.Id}/changes/{change}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PutAsync($"{Releases}/{spring.Id}/changes/{await TicketAsync("incident")}")).StatusCode);

        Assert.Equal(change, Assert.Single((await Manager.GetJsonAsync<ReleaseDto>($"{Releases}/{spring.Id}")).Changes).Id);
        Assert.Equal("Spring", (await Manager.GetJsonAsync<WorkItemReleaseDto>($"/api/v1/work-items/{change}/release")).Release?.Name);
        Assert.Equal(1, Assert.Single((await Manager.GetJsonAsync<ReleaseList>(Releases)).Items, r => r.Id == spring.Id).Changes);

        Assert.Equal(HttpStatusCode.NoContent, (await Manager.DeleteAsync($"{Releases}/{spring.Id}/changes/{change}")).StatusCode);
        Assert.Null((await Manager.GetJsonAsync<WorkItemReleaseDto>($"/api/v1/work-items/{change}/release")).Release);
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.PutAsync($"{Releases}/{summer.Id}/changes/{change}")).StatusCode);

        // The change outlives its release.
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Releases}/{summer.Id}", null, summer.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Manager.GetAsync($"/api/v1/work-items/{change}")).StatusCode);
    }

    [Fact]
    public async Task Readers_see_only_changes_within_their_reach()
    {
        _postgres.SkipIfUnavailable();
        var (release, change) = (await ReleaseAsync("Hidden"), await TicketAsync("change"));
        await Manager.PutAsync($"{Releases}/{release.Id}/changes/{change}");

        var seen = await Agent.GetJsonAsync<ReleaseDto>($"{Releases}/{release.Id}");

        Assert.Empty(seen.Changes);
        Assert.Equal(1, seen.HiddenChanges);
        Assert.Equal(HttpStatusCode.NotFound, (await Agent.GetAsync($"/api/v1/work-items/{change}/release")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.PostAsync(Releases, new { name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Agent.DeleteAsync($"{Releases}/{release.Id}/changes/{change}")).StatusCode);
    }

    [Fact]
    public async Task Updates_need_the_current_version_and_a_window_that_makes_sense()
    {
        _postgres.SkipIfUnavailable();
        var release = await ReleaseAsync("Draft");
        var url = $"{Releases}/{release.Id}";
        var request = new { name = "Draft", status = "Scheduled", plan = "Steps", plannedStartAt = "2027-03-01T20:00:00+01:00", plannedEndAt = "2027-03-01T23:00:00+01:00" };

        var updated = await ReadAsync<ReleaseDto>(await Manager.SendIfMatchAsync(HttpMethod.Put, url, request, release.Version));

        Assert.Equal((ReleaseStatus.Scheduled, "Steps", new DateTimeOffset(2027, 3, 1, 19, 0, 0, TimeSpan.Zero)), (updated.Status, updated.Plan, updated.PlannedStartAt));
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Manager.SendIfMatchAsync(HttpMethod.Put, url, request, release.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Manager.PutAsync(url, request)).StatusCode);
        var backwards = new { name = " ", plannedStartAt = "2027-03-02T00:00:00Z", plannedEndAt = "2027-03-01T00:00:00Z" };
        var refused = await Manager.SendIfMatchAsync(HttpMethod.Put, url, backwards, updated.Version);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var body = await refused.Content.ReadAsStringAsync(Ct);
        Assert.Contains("plannedEndAt", body, StringComparison.Ordinal);
        Assert.Contains("\"name\"", body, StringComparison.Ordinal);
    }
}
