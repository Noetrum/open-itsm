using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.Sla.Application;
using Noetrum.Modules.Sla.Contracts;
using Noetrum.Modules.Sla.Data;
using Noetrum.Modules.Sla.Domain;
using Noetrum.Persistence.Outbox;
using Noetrum.SharedKernel.Outbox;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>SLA calendars, policies, timers, warnings and breaches against real Postgres, on a fake clock.</summary>
[Collection(OutboxTestGroup.Name)]
public sealed class SlaTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Calendars = "/api/v1/sla/calendars";
    private const string Policies = "/api/v1/sla/policies";
    private const string WorkItems = "/api/v1/work-items";

    private static readonly string[] Weekdays = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"];

    /// <summary>Monday 2027-01-04, 09:00 UTC (London is on UTC in January).</summary>
    private static readonly DateTimeOffset Monday9 = new(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);

    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;
    private readonly FakeTimeProvider _time = new(Monday9);

    public SlaTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString).WithServices(services => services.AddSingleton<TimeProvider>(_time));
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private ApiClient ConfigAdmin => new(_http!, "cora", "itsm-config-admins");

    private ApiClient DeskManager => new(_http!, "mia", "itsm-desk-managers");

    private ApiClient Person(string subject, string? groups = null) => new(_http!, subject, groups, claims: $"name={subject};email={subject}@example.test");

    private static string Unique(string name) => $"{name}_{Guid.NewGuid():N}"[..20];

    /// <summary>A condition that only matches this test's items, since policies are shared by the class's tests.</summary>
    private static JsonObject TitleContains(string marker) => new() { ["in"] = new JsonArray(marker, new JsonObject { ["var"] = "title" }) };

    private async Task DrainAsync()
    {
        var dispatcher = _factory!.Services.GetRequiredService<OutboxDispatcher>();
        for (var i = 0; i < 50; i++)
        {
            if (await dispatcher.DispatchBatchAsync(Ct) == 0)
            {
                return;
            }
        }

        Assert.Fail("The outbox never drained.");
    }

    private async Task CheckTimersAsync()
    {
        var worker = _factory!.Services.GetRequiredService<SlaBreachWorker>();
        while (await worker.CheckBatchAsync(Ct) > 0)
        {
        }
    }

    private async Task<string> CreateAlwaysOpenCalendarAsync()
    {
        var key = Unique("always");
        Assert.Equal(HttpStatusCode.Created, (await ConfigAdmin.PostAsync(Calendars, new { key, name = "24x7", timeZone = "UTC", alwaysOpen = true })).StatusCode);
        return key;
    }

    private async Task<string> CreatePolicyAsync(string calendarKey, JsonObject condition, int? responseMinutes, int? resolutionMinutes, string typeKey = "incident", int order = 0)
    {
        var key = Unique("policy");
        var response = await ConfigAdmin.PostAsync(Policies, new { key, name = $"Policy {key}", typeKey, calendarKey, responseMinutes, resolutionMinutes, condition, order });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return key;
    }

    private async Task<(Guid Id, string ExternalId)> CreateLinkedGroupAsync()
    {
        var key = Unique("team").Replace('_', '-');
        var response = await Root.PostAsync("/api/v1/groups", new { key, name = "Service desk", externalId = $"idp-{key}" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!["id"]!.GetValue<Guid>(), $"idp-{key}");
    }

    private static async Task<WorkItemDto> CreateItemAsync(ApiClient who, object request)
    {
        var response = await who.PostAsync(WorkItems, request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<WorkItemDto>(ApiClient.Json, Ct))!;
    }

    private async Task PatchAsync(Guid id, string patch)
    {
        var current = await DeskManager.GetAsync($"{WorkItems}/{id}");
        var response = await DeskManager.PatchAsync($"{WorkItems}/{id}", patch, current.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<WorkItemSlaDto> SlaAsync(Guid id, ApiClient? who = null) => await (who ?? DeskManager).GetJsonAsync<WorkItemSlaDto>($"{WorkItems}/{id}/sla");

    private async Task<List<SlaEvents.TimerPayload>> SlaEventsAsync(string type, Guid workItemId)
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<OutboxDbContext>();
        var payloads = await outbox.OutboxMessages.AsNoTracking().Where(m => m.Type == type).Select(m => m.Payload).ToListAsync(Ct);
        return [.. payloads.Select(p => System.Text.Json.JsonSerializer.Deserialize<SlaEvents.TimerPayload>(p, ApiClient.Json)!).Where(p => p.Id == workItemId)];
    }

    [Fact]
    public async Task Calendars_and_policies_are_managed_with_etags_by_sla_managers_only()
    {
        _postgres.SkipIfUnavailable();
        var key = Unique("uk_office");
        var agent = Person(Unique("agent"), "itsm-agents");
        var definition = new
        {
            key,
            name = "UK office",
            timeZone = "Europe/London",
            hours = Weekdays.Select(day => new { day, start = "09:00", end = "17:30" }),
            holidays = new[] { new { date = "2027-12-27", name = "Christmas (substitute day)" } },
        };

        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync(Calendars)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.PostAsync(Calendars, definition)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync(Policies)).StatusCode);

        var created = await ConfigAdmin.PostAsync(Calendars, definition);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var calendar = (await created.Content.ReadFromJsonAsync<SlaCalendarDto>(ApiClient.Json, Ct))!;
        Assert.Equal(5, calendar.Hours.Count);
        Assert.Equal(new DateOnly(2027, 12, 27), Assert.Single(calendar.Holidays).Date);
        Assert.Equal(HttpStatusCode.Conflict, (await ConfigAdmin.PostAsync(Calendars, definition)).StatusCode);

        var invalid = await ConfigAdmin.PostAsync(Calendars, new { key = Unique("bad"), name = "Bad", timeZone = "Mars/Olympus", hours = new[] { new { day = "Monday", start = "17:00", end = "09:00" } } });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var errors = (await invalid.Content.ReadFromJsonAsync<JsonObject>(Ct))!["errors"]!.AsObject();
        Assert.True(errors.ContainsKey("timeZone"));
        Assert.True(errors.ContainsKey("hours[0]"));

        // Updates need the current ETag; desk managers hold sla.manage too.
        var url = $"{Calendars}/{key}";
        var update = new { name = "UK office (extended)", timeZone = "Europe/London", hours = Weekdays.Select(day => new { day, start = "08:00", end = "18:00" }) };
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await DeskManager.PutAsync(url, update)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await DeskManager.SendIfMatchAsync(HttpMethod.Put, url, update, "\"1\"")).StatusCode);
        var updated = await DeskManager.SendIfMatchAsync(HttpMethod.Put, url, update, created.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.NotEqual(created.Headers.ETag.Tag, updated.Headers.ETag!.Tag);
        Assert.Empty((await updated.Content.ReadFromJsonAsync<SlaCalendarDto>(ApiClient.Json, Ct))!.Holidays);

        // Policies must name a work item type, an existing calendar and at least one target.
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfigAdmin.PostAsync(Policies, new { key = Unique("p"), name = "P", typeKey = "incident", calendarKey = "no_such_calendar", resolutionMinutes = 60 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfigAdmin.PostAsync(Policies, new { key = Unique("p"), name = "P", typeKey = "no_such_type", calendarKey = key, resolutionMinutes = 60 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfigAdmin.PostAsync(Policies, new { key = Unique("p"), name = "P", typeKey = "incident", calendarKey = key })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfigAdmin.PostAsync(Policies, new { key = Unique("p"), name = "P", typeKey = "incident", calendarKey = key, resolutionMinutes = 60, condition = new { no_such_operator = 1 } })).StatusCode);
        var policyKey = Unique("p");
        var policy = await ConfigAdmin.PostAsync(Policies, new { key = policyKey, name = "P", typeKey = "work_item", calendarKey = key, responseMinutes = 30, resolutionMinutes = 480, condition = TitleContains(Unique("never")) });
        Assert.Equal(HttpStatusCode.Created, policy.StatusCode);
        var listed = Assert.Single(await ConfigAdmin.GetJsonAsync<List<SlaPolicyDto>>(Policies), p => p.Key == policyKey);
        Assert.Equal((key, 30, 480), (listed.CalendarKey, listed.ResponseMinutes, listed.ResolutionMinutes));

        // A calendar in use can't be deleted; once its policy is gone it can.
        var calendarTag = updated.Headers.ETag.Tag;
        Assert.Equal(HttpStatusCode.Conflict, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, url, null, calendarTag)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await ConfigAdmin.DeleteAsync($"{Policies}/{policyKey}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, $"{Policies}/{policyKey}", null, policy.Headers.ETag!.Tag)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Delete, url, null, calendarTag)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ConfigAdmin.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Timers_pause_resume_warn_and_breach_and_the_assignee_hears_about_it()
    {
        _postgres.SkipIfUnavailable();
        var marker = Unique("vip");
        var calendar = await CreateAlwaysOpenCalendarAsync();
        var urgent = await CreatePolicyAsync(calendar, new JsonObject { ["and"] = new JsonArray(TitleContains(marker), JsonNode.Parse("""{"==":[{"var":"priority"},1]}""")) }, 60, 240, order: 1);
        await CreatePolicyAsync(calendar, TitleContains(marker), null, 480, order: 10);

        var (groupId, groupExternalId) = await CreateLinkedGroupAsync();
        var agent = Person(Unique("agent"), $"itsm-agents,{groupExternalId}");
        var agentId = await agent.PersonIdAsync();
        var requester = Person(Unique("req"));
        var item = await CreateItemAsync(DeskManager, new { typeKey = "incident", title = $"Payroll down {marker}", priority = 1, requesterId = await requester.PersonIdAsync(), assignmentGroupId = groupId, assigneeId = agentId });
        await DrainAsync();

        var sla = await SlaAsync(item.Id);
        Assert.Equal(urgent, sla.PolicyKey);
        var response = sla.Timers.Single(t => t.Kind == SlaTimerKind.Response);
        var resolution = sla.Timers.Single(t => t.Kind == SlaTimerKind.Resolution);
        Assert.Equal((SlaTimerStatus.Running, 60, 0, 60, false), (response.Status, response.TargetMinutes, response.ElapsedMinutes, response.RemainingMinutes, response.IsBreached));
        Assert.Equal(Monday9.AddMinutes(60), response.DueAt);
        Assert.Equal(Monday9.AddMinutes(240), resolution.DueAt);

        // 46 minutes in, past the 75% mark: one warning, to the assignee.
        _time.Advance(TimeSpan.FromMinutes(46));
        await CheckTimersAsync();
        await CheckTimersAsync();
        Assert.Single(await SlaEventsAsync(SlaEvents.Warning, item.Id));
        await DrainAsync();
        var warning = Assert.Single((await agent.GetJsonAsync<NotificationPage>("/api/v1/me/notifications")).Items, n => n.Kind == NotificationKind.SlaWarning);
        Assert.Equal($"{item.Number} is close to its response target", warning.Summary);
        Assert.DoesNotContain((await requester.GetJsonAsync<NotificationPage>("/api/v1/me/notifications")).Items, n => n.Kind is NotificationKind.SlaWarning or NotificationKind.SlaBreached);

        // 61 minutes in: breached.
        _time.Advance(TimeSpan.FromMinutes(15));
        await CheckTimersAsync();
        var breach = Assert.Single(await SlaEventsAsync(SlaEvents.Breached, item.Id));
        Assert.Equal(("Response", Monday9.AddMinutes(60), urgent), (breach.Timer, breach.DueAt, breach.PolicyKey));
        await DrainAsync();
        Assert.Single((await agent.GetJsonAsync<NotificationPage>("/api/v1/me/notifications")).Items, n => n.Kind == NotificationKind.SlaBreached);
        response = (await SlaAsync(item.Id)).Timers.Single(t => t.Kind == SlaTimerKind.Response);
        Assert.Equal((SlaTimerStatus.Running, true, -1), (response.Status, response.IsBreached, response.RemainingMinutes));

        // The agent replies publicly: met, late.
        Assert.Equal(HttpStatusCode.Created, (await agent.PostAsync($"{WorkItems}/{item.Id}/notes", new { body = "Looking into it", visibility = "Public" })).StatusCode);
        await DrainAsync();
        response = (await SlaAsync(item.Id)).Timers.Single(t => t.Kind == SlaTimerKind.Response);
        Assert.Equal((SlaTimerStatus.Met, true, Monday9.AddMinutes(61)), (response.Status, response.IsBreached, response.MetAt));

        // On hold at 70 minutes; three hours later the resolution clock still shows 70.
        _time.Advance(TimeSpan.FromMinutes(9));
        await PatchAsync(item.Id, """{"status":"on_hold"}""");
        await DrainAsync();
        _time.Advance(TimeSpan.FromHours(3));
        await CheckTimersAsync();
        resolution = (await SlaAsync(item.Id)).Timers.Single(t => t.Kind == SlaTimerKind.Resolution);
        Assert.Equal((SlaTimerStatus.Paused, 70, (DateTimeOffset?)null, false), (resolution.Status, resolution.ElapsedMinutes, resolution.DueAt, resolution.IsBreached));

        // Back in progress: 170 minutes left from now. Then resolved in time.
        await PatchAsync(item.Id, """{"status":"in_progress"}""");
        await DrainAsync();
        resolution = (await SlaAsync(item.Id)).Timers.Single(t => t.Kind == SlaTimerKind.Resolution);
        Assert.Equal((SlaTimerStatus.Running, _time.GetUtcNow().AddMinutes(170)), (resolution.Status, resolution.DueAt));
        _time.Advance(TimeSpan.FromMinutes(30));
        await PatchAsync(item.Id, """{"status":"resolved","resolutionCode":"solved_permanently"}""");
        await DrainAsync();
        resolution = (await SlaAsync(item.Id)).Timers.Single(t => t.Kind == SlaTimerKind.Resolution);
        Assert.Equal((SlaTimerStatus.Met, 100, false, _time.GetUtcNow()), (resolution.Status, resolution.ElapsedMinutes, resolution.IsBreached, resolution.MetAt));

        // Delivering every event again (at least once) and checking again changes nothing.
        var before = await SlaAsync(item.Id);
        await using (var scope = _factory!.Services.CreateAsyncScope())
        {
            var outbox = scope.ServiceProvider.GetRequiredService<OutboxDbContext>();
            var handler = scope.ServiceProvider.GetServices<IOutboxHandler>().OfType<SlaOutboxHandler>().Single();
            var id = item.Id.ToString();
            var messages = await outbox.OutboxMessages.AsNoTracking().Where(m => m.Type.StartsWith("workitem.")).ToListAsync(Ct);
            foreach (var message in messages.Where(m => m.Payload.Contains(id, StringComparison.Ordinal)))
            {
                await handler.HandleAsync(message, Ct);
            }
        }

        _time.Advance(TimeSpan.FromDays(2));
        await CheckTimersAsync();
        var after = await SlaAsync(item.Id);
        Assert.Equal(before.Timers, after.Timers);
        Assert.Single(await SlaEventsAsync(SlaEvents.Warning, item.Id));
        Assert.Single(await SlaEventsAsync(SlaEvents.Breached, item.Id));
    }

    [Fact]
    public async Task The_dashboard_report_counts_sla_attainment_and_overdue_items_in_the_callers_scope()
    {
        _postgres.SkipIfUnavailable();
        var marker = Unique("dash");
        var calendar = await CreateAlwaysOpenCalendarAsync();
        await CreatePolicyAsync(calendar, TitleContains(marker), 60, 240);
        var (groupId, groupExternalId) = await CreateLinkedGroupAsync();
        var agent = Person(Unique("agent"), $"itsm-agents,{groupExternalId}");
        var lead = Person(Unique("lead"), $"itsm-team-leads,{groupExternalId}");

        var answered = await CreateItemAsync(DeskManager, new { typeKey = "incident", title = $"Answered {marker}", priority = 3, assignmentGroupId = groupId });
        var ignored = await CreateItemAsync(DeskManager, new { typeKey = "incident", title = $"Ignored {marker}", priority = 3, assignmentGroupId = groupId });
        var fixedFast = await CreateItemAsync(DeskManager, new { typeKey = "incident", title = $"Fixed {marker}", priority = 3, assignmentGroupId = groupId });
        await DrainAsync();

        _time.Advance(TimeSpan.FromMinutes(5));
        await PatchAsync(fixedFast.Id, """{"status":"resolved","resolutionCode":"solved_permanently"}""");
        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.Created, (await agent.PostAsync($"{WorkItems}/{answered.Id}/notes", new { body = "On it", visibility = "Public" })).StatusCode);
        await DrainAsync();

        // 61 minutes in. The breach sweep hasn't run, but the ignored item is already past its response target.
        _time.Advance(TimeSpan.FromMinutes(51));
        var report = await lead.GetJsonAsync<WorkItemReport>("/api/v1/reports/work-items?days=7");

        Assert.Equal(
            [new ReportSla("Response", 2, 1, 0, 1, 66.7), new ReportSla("Resolution", 1, 0, 2, 0, 100)],
            report.Sla);
        Assert.Equal(
            [new ReportSla("Response", 1, 1, 0, 1, 50), new ReportSla("Resolution", 0, 0, 2, 0, null)],
            report.OpenSla);
        Assert.Equal(2, report.OpenByAge.Single(a => a.Key == "lt1d").Count);
        Assert.Equal(0, report.OpenByAge.Where(a => a.Key != "lt1d").Sum(a => a.Count));
        Assert.Equal(1.0, report.MeanOpenAgeHours);

        // A week on, the open items have aged and the sweep agrees about the breach.
        _time.Advance(TimeSpan.FromDays(8));
        await CheckTimersAsync();
        report = await lead.GetJsonAsync<WorkItemReport>("/api/v1/reports/work-items?days=1");
        Assert.Equal(2, report.OpenByAge.Single(a => a.Key == "7to30d").Count);
        Assert.Equal([new ReportSla("Response", 1, 1, 0, 1, 50), new ReportSla("Resolution", 0, 2, 0, 2, 0)], report.OpenSla);
        Assert.Empty(report.Sla!);
    }

    [Fact]
    public async Task Business_hours_and_holidays_set_the_due_time_and_a_new_holiday_never_causes_a_false_breach()
    {
        _postgres.SkipIfUnavailable();
        var marker = Unique("office");
        var key = Unique("london");
        var created = await ConfigAdmin.PostAsync(Calendars, new { key, name = "London office", timeZone = "Europe/London", hours = Weekdays.Select(day => new { day, start = "09:00", end = "17:00" }) });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // On the root type, so it applies to incidents (derived) too.
        await CreatePolicyAsync(key, TitleContains(marker), null, 120, typeKey: "work_item");

        // Friday 16:00: one hour on Friday, the second on Monday morning.
        _time.SetUtcNow(new DateTimeOffset(2027, 1, 8, 16, 0, 0, TimeSpan.Zero));
        var item = await CreateItemAsync(DeskManager, new { typeKey = "incident", title = $"Printer jam {marker}" });
        await DrainAsync();
        var resolution = Assert.Single((await SlaAsync(item.Id)).Timers);
        Assert.Equal((SlaTimerKind.Resolution, key), (resolution.Kind, resolution.CalendarKey));
        Assert.Equal(new DateTimeOffset(2027, 1, 11, 10, 0, 0, TimeSpan.Zero), resolution.DueAt);

        // Over the weekend the clock doesn't move.
        _time.SetUtcNow(new DateTimeOffset(2027, 1, 10, 12, 0, 0, TimeSpan.Zero));
        Assert.Equal(60, Assert.Single((await SlaAsync(item.Id)).Timers).ElapsedMinutes);

        // Monday becomes a holiday after the timer started. At Monday 10:30 the worker re-checks against the
        // calendar as it is now: no breach, due Tuesday 10:00.
        var update = new { name = "London office", timeZone = "Europe/London", hours = Weekdays.Select(day => new { day, start = "09:00", end = "17:00" }), holidays = new[] { new { date = "2027-01-11" } } };
        Assert.Equal(HttpStatusCode.OK, (await ConfigAdmin.SendIfMatchAsync(HttpMethod.Put, $"{Calendars}/{key}", update, created.Headers.ETag!.Tag)).StatusCode);
        _time.SetUtcNow(new DateTimeOffset(2027, 1, 11, 10, 30, 0, TimeSpan.Zero));
        await CheckTimersAsync();
        Assert.Empty(await SlaEventsAsync(SlaEvents.Breached, item.Id));
        resolution = Assert.Single((await SlaAsync(item.Id)).Timers);
        Assert.Equal((false, new DateTimeOffset(2027, 1, 12, 10, 0, 0, TimeSpan.Zero)), (resolution.IsBreached, resolution.DueAt));

        // Tuesday 10:01: breached.
        _time.SetUtcNow(new DateTimeOffset(2027, 1, 12, 10, 1, 0, TimeSpan.Zero));
        await CheckTimersAsync();
        Assert.Single(await SlaEventsAsync(SlaEvents.Breached, item.Id));
    }

    [Fact]
    public async Task Listed_timers_leave_out_items_the_caller_cannot_read_and_items_without_an_sla()
    {
        _postgres.SkipIfUnavailable();
        var marker = Unique("list");
        await CreatePolicyAsync(await CreateAlwaysOpenCalendarAsync(), TitleContains(marker), 30, 240);
        var requester = Person(Unique("req"));
        var other = Person(Unique("other"));
        var mine = await CreateItemAsync(requester, new { typeKey = "incident", title = $"Mine {marker}" });
        var theirs = await CreateItemAsync(other, new { typeKey = "incident", title = $"Theirs {marker}" });
        var untimed = await CreateItemAsync(requester, new { typeKey = "incident", title = "No policy applies" });
        await DrainAsync();
        _time.Advance(TimeSpan.FromMinutes(31));

        static string Url(params Guid[] ids) => $"{WorkItems}/sla?{string.Join('&', ids.Select(id => $"id={id}"))}";
        var url = Url(mine.Id, theirs.Id, untimed.Id, Guid.NewGuid(), mine.Id);

        var seen = Assert.Single(await requester.GetJsonAsync<List<WorkItemSlaDto>>(url));
        var single = await SlaAsync(mine.Id, requester);
        Assert.Equal((mine.Id, single.PolicyKey, single.PolicyName), (seen.WorkItemId, seen.PolicyKey, seen.PolicyName));
        Assert.Equal(single.Timers.OrderBy(t => t.Kind), seen.Timers);
        Assert.True(seen.Timers[0].IsBreached);

        Assert.Equal(
            new[] { mine.Id, theirs.Id }.Order(),
            (await DeskManager.GetJsonAsync<List<WorkItemSlaDto>>(url)).Select(s => s.WorkItemId).Order());

        Assert.Empty(await requester.GetJsonAsync<List<WorkItemSlaDto>>($"{WorkItems}/sla"));
        Assert.Equal(HttpStatusCode.BadRequest, (await requester.GetAsync(Url([.. Enumerable.Range(0, WorkItemSlaService.MaxListed + 1).Select(_ => Guid.NewGuid())]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await requester.GetAsync($"{WorkItems}/sla?id=nonsense")).StatusCode);
    }

    [Fact]
    public async Task Sla_views_follow_the_items_read_access_and_only_staff_replies_count_as_a_response()
    {
        _postgres.SkipIfUnavailable();
        var marker = Unique("scope");
        var calendar = await CreateAlwaysOpenCalendarAsync();

        // A policy tried first whose stored condition can no longer be evaluated (say, an operator was retired)
        // never applies: it fails closed and the next policy is chosen.
        var broken = await CreatePolicyAsync(calendar, TitleContains(marker), 1, 1, order: -1);
        await using (var setup = _factory!.Services.CreateAsyncScope())
        {
            var slaDb = setup.ServiceProvider.GetRequiredService<SlaDbContext>();
            var stored = await slaDb.Policies.SingleAsync(p => p.Key == broken, Ct);
            stored.Condition = JsonNode.Parse("""{"retired_operator": [1]}""")!.AsObject();
            await slaDb.SaveChangesAsync(Ct);
        }

        var standard = await CreatePolicyAsync(calendar, TitleContains(marker), 30, 240);

        var requester = Person(Unique("req"));
        var stranger = Person(Unique("other"));
        var item = await CreateItemAsync(requester, new { typeKey = "incident", title = $"Laptop broken {marker}" });
        var untimed = await CreateItemAsync(requester, new { typeKey = "incident", title = "No policy applies" });
        await DrainAsync();

        // The requester can read their item and its SLA. Anyone else without access gets 404, the same as for an
        // item that doesn't exist, and so does the configuration admin, who has no ticket access.
        var mine = await SlaAsync(item.Id, requester);
        Assert.Equal((standard, 2), (mine.PolicyKey, mine.Timers.Count));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"{WorkItems}/{item.Id}/sla")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"{WorkItems}/{Guid.NewGuid()}/sla")).StatusCode);
        var adminView = await ConfigAdmin.GetAsync($"{WorkItems}/{item.Id}/sla");
        Assert.True(adminView.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden, $"Got {adminView.StatusCode}");
        var none = await SlaAsync(untimed.Id, requester);
        Assert.Null(none.PolicyKey);
        Assert.Empty(none.Timers);

        // Neither the requester's own reply nor an internal note is a response; a staff member's public note is.
        var url = $"{WorkItems}/{item.Id}/notes";
        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.Created, (await requester.PostAsync(url, new { body = "Any news?", visibility = "Public" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await DeskManager.PostAsync(url, new { body = "Check the warranty", visibility = "Internal" })).StatusCode);
        await DrainAsync();
        Assert.Equal(SlaTimerStatus.Running, (await SlaAsync(item.Id)).Timers.Single(t => t.Kind == SlaTimerKind.Response).Status);

        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.Created, (await DeskManager.PostAsync(url, new { body = "We'll swap it today", visibility = "Public" })).StatusCode);
        await DrainAsync();
        var response = (await SlaAsync(item.Id)).Timers.Single(t => t.Kind == SlaTimerKind.Response);
        Assert.Equal((SlaTimerStatus.Met, 10, false), (response.Status, response.ElapsedMinutes, response.IsBreached));

        await using var scope = _factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SlaDbContext>();
        Assert.False(await db.ItemEvents.AnyAsync(e => e.WorkItemId == untimed.Id, Ct));
        Assert.False((await db.Items.SingleAsync(i => i.WorkItemId == untimed.Id, Ct)).HasSla);
    }
}
