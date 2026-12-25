using Noetrum.Modules.Sla.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Sla.Tests;

public sealed class SlaClockTests
{
    private static readonly DayOfWeek[] Weekdays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    /// <summary>Monday to Friday, 09:00-17:00 UTC.</summary>
    private static readonly BusinessCalendar Office = new(TimeZoneInfo.Utc, false, Weekdays.Select(d => new WorkingInterval(d, 9 * 60, 17 * 60)), []);

    /// <summary>Monday 2027-01-04, 09:00 UTC.</summary>
    private static readonly DateTimeOffset Monday9 = new(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset Day(int dayOfMonth, int hour, int minute = 0) => new(2027, 1, dayOfMonth, hour, minute, 0, TimeSpan.Zero);

    private static ClockEvent State(DateTimeOffset at, StateCategory category) => new(at, ClockEventKind.StateChanged, category);

    private static ClockEvent Reply(DateTimeOffset at) => new(at, ClockEventKind.Responded);

    private static TimerState Response(params ClockEvent[] events) =>
        SlaClock.Compute(SlaTimerKind.Response, Monday9, StateCategory.New, events, TimeSpan.FromHours(4), 0.75, Office);

    private static TimerState Resolution(TimeSpan target, params ClockEvent[] events) =>
        SlaClock.Compute(SlaTimerKind.Resolution, Monday9, StateCategory.New, events, target, 0.75, Office);

    [Fact]
    public void A_new_item_runs_both_timers_towards_projected_targets()
    {
        var response = Response();
        Assert.Equal(SlaTimerStatus.Running, response.Status);
        Assert.Equal(Monday9, response.RunningSince);
        Assert.Equal(Day(4, 13), response.DueAt);
        Assert.Equal(Day(4, 12), response.WarnAt);

        // Sixteen business hours from Monday 09:00 is Tuesday 17:00; the warning at twelve is Tuesday 13:00.
        var resolution = Resolution(TimeSpan.FromHours(16));
        Assert.Equal(Day(5, 17), resolution.DueAt);
        Assert.Equal(Day(5, 13), resolution.WarnAt);
        Assert.Equal(TimeSpan.FromHours(3), resolution.ElapsedAt(Day(4, 12), Office));
        Assert.Equal(TimeSpan.FromHours(8), resolution.ElapsedAt(Day(4, 23), Office));
    }

    [Fact]
    public void A_public_reply_meets_the_response()
    {
        var state = Response(Reply(Day(4, 10, 30)));
        Assert.Equal(SlaTimerStatus.Met, state.Status);
        Assert.Equal(Day(4, 10, 30), state.MetAt);
        Assert.Null(state.DueAt);
        Assert.Null(state.WarnAt);
        Assert.Null(state.RunningSince);
        Assert.Equal(TimeSpan.FromMinutes(90), state.ElapsedBefore);
    }

    [Fact]
    public void Leaving_new_meets_the_response_but_moving_within_new_doesnt()
    {
        Assert.Equal(Day(4, 11), Response(State(Day(4, 11), StateCategory.Active)).MetAt);
        Assert.Equal(Day(4, 11), Response(State(Day(4, 11), StateCategory.Pending)).MetAt);
        Assert.Equal(Day(4, 11), Response(State(Day(4, 11), StateCategory.Resolved)).MetAt);
        Assert.Equal(SlaTimerStatus.Running, Response(State(Day(4, 11), StateCategory.New)).Status);

        // An item created already in progress was responded to at once.
        var created = SlaClock.Compute(SlaTimerKind.Response, Monday9, StateCategory.Active, [], TimeSpan.FromHours(4), 0.75, Office);
        Assert.Equal((SlaTimerStatus.Met, Monday9, TimeSpan.Zero), (created.Status, created.MetAt, created.ElapsedBefore));
    }

    [Fact]
    public void A_late_response_is_a_breach_and_keeps_its_due_time()
    {
        var state = Response(Reply(Day(4, 15)));
        Assert.Equal(SlaTimerStatus.Met, state.Status);
        Assert.Equal(Day(4, 13), state.DueAt);
        Assert.Equal(Day(4, 12), state.WarnAt);
    }

    [Fact]
    public void Meeting_a_target_exactly_on_time_is_not_a_breach()
    {
        var state = Response(Reply(Day(4, 13)));
        Assert.Null(state.DueAt);
        Assert.Equal(Day(4, 12), state.WarnAt);
    }

    [Fact]
    public void Resolution_pauses_while_pending()
    {
        // Two hours of work, then waiting on the requester from Monday 11:00 to Tuesday 11:00, then active again.
        var state = Resolution(TimeSpan.FromHours(8), State(Day(4, 11), StateCategory.Pending), State(Day(5, 11), StateCategory.Active));
        Assert.Equal(SlaTimerStatus.Running, state.Status);
        Assert.Equal(TimeSpan.FromHours(2), state.ElapsedBefore);
        Assert.Equal(Day(5, 11), state.RunningSince);
        Assert.Equal(Day(5, 17), state.DueAt);

        var paused = Resolution(TimeSpan.FromHours(8), State(Day(4, 11), StateCategory.Pending));
        Assert.Equal(SlaTimerStatus.Paused, paused.Status);
        Assert.Null(paused.RunningSince);
        Assert.Null(paused.DueAt);
        Assert.Equal(TimeSpan.FromHours(2), paused.ElapsedAt(Day(20, 12), Office));
    }

    [Fact]
    public void A_pause_over_the_weekend_costs_nothing_either_way()
    {
        // Pending from Friday 16:00 to Monday 10:00: the weekend was closed anyway, and Monday's first hour is paused.
        var start = Day(4, 9);
        var events = new[] { State(Day(8, 16), StateCategory.Pending), State(Day(11, 10), StateCategory.Active) };
        var state = SlaClock.Compute(SlaTimerKind.Resolution, start, StateCategory.New, events, TimeSpan.FromHours(40), 0, Office);
        Assert.Equal(TimeSpan.FromHours(39), state.ElapsedBefore);
        Assert.Equal(Day(11, 11), state.DueAt);
        Assert.Null(state.WarnAt);
    }

    [Fact]
    public void Resolving_meets_the_target_and_reopening_resumes_it()
    {
        var resolved = Resolution(TimeSpan.FromHours(8), State(Day(4, 12), StateCategory.Resolved));
        Assert.Equal((SlaTimerStatus.Met, Day(4, 12), TimeSpan.FromHours(3)), (resolved.Status, resolved.MetAt, resolved.ElapsedBefore));
        Assert.Null(resolved.DueAt);

        // Reopened Tuesday 09:00 with three hours used: five left, due Tuesday 14:00.
        var reopened = Resolution(TimeSpan.FromHours(8), State(Day(4, 12), StateCategory.Resolved), State(Day(5, 9), StateCategory.Active));
        Assert.Equal((SlaTimerStatus.Running, (DateTimeOffset?)null, Day(5, 14)), (reopened.Status, reopened.MetAt, reopened.DueAt));

        // Resolved again at Tuesday 10:00: the met time is the last resolution.
        var again = Resolution(TimeSpan.FromHours(8), State(Day(4, 12), StateCategory.Resolved), State(Day(5, 9), StateCategory.Active), State(Day(5, 10), StateCategory.Resolved));
        Assert.Equal((SlaTimerStatus.Met, Day(5, 10), TimeSpan.FromHours(4)), (again.Status, again.MetAt, again.ElapsedBefore));
    }

    [Fact]
    public void Closing_a_resolved_item_keeps_the_resolution_time()
    {
        var state = Resolution(TimeSpan.FromHours(8), State(Day(4, 12), StateCategory.Resolved), State(Day(6, 12), StateCategory.Closed));
        Assert.Equal(Day(4, 12), state.MetAt);
        Assert.Equal(SlaTimerStatus.Met, state.Status);
    }

    [Fact]
    public void A_breach_before_a_pause_is_kept()
    {
        var state = Resolution(TimeSpan.FromHours(2), State(Day(4, 14), StateCategory.Pending));
        Assert.Equal(SlaTimerStatus.Paused, state.Status);
        Assert.Equal(Day(4, 11), state.DueAt);
        Assert.Equal(Day(4, 10, 30), state.WarnAt);
    }

    [Fact]
    public void Delivery_order_doesnt_matter()
    {
        var events = new[]
        {
            State(Day(4, 11), StateCategory.Pending), State(Day(5, 11), StateCategory.Active), Reply(Day(4, 10)), State(Day(5, 15), StateCategory.Resolved),
        };
        var forwards = Resolution(TimeSpan.FromHours(8), events);
        var backwards = Resolution(TimeSpan.FromHours(8), [.. events.Reverse()]);
        Assert.Equal(forwards, backwards);
        Assert.Equal(Response(events), Response([.. events.Reverse()]));
        Assert.Equal(Day(4, 10), Response(events).MetAt);
    }

    [Fact]
    public void Events_stamped_before_the_start_count_from_the_start()
    {
        var state = Response(Reply(Day(3, 12)));
        Assert.Equal(Monday9, state.MetAt);
    }

    [Fact]
    public void Replies_dont_affect_resolution()
    {
        Assert.Equal(Resolution(TimeSpan.FromHours(8)), Resolution(TimeSpan.FromHours(8), Reply(Day(4, 10))));
    }

    [Fact]
    public void A_target_out_of_the_calendars_reach_has_no_due_time()
    {
        var never = new BusinessCalendar(TimeZoneInfo.Utc, false, [], []);
        var state = SlaClock.Compute(SlaTimerKind.Resolution, Monday9, StateCategory.New, [], TimeSpan.FromHours(1), 0.75, never);
        Assert.Equal(SlaTimerStatus.Running, state.Status);
        Assert.Null(state.DueAt);
        Assert.Null(state.WarnAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-0.5)]
    public void Warnings_are_off_outside_zero_to_one(double fraction) =>
        Assert.Null(SlaClock.Compute(SlaTimerKind.Response, Monday9, StateCategory.New, [], TimeSpan.FromHours(4), fraction, Office).WarnAt);

    [Fact]
    public void Targets_must_be_positive() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SlaClock.Compute(SlaTimerKind.Response, Monday9, StateCategory.New, [], TimeSpan.Zero, 0.75, Office));
}
