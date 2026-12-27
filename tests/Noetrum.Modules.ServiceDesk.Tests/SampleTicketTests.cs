using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.ServiceDesk.Tests;

/// <summary>The sample tickets' dates count from the load, so they have to work out on any weekday, at any time of day.</summary>
public sealed class SampleTicketTests
{
    // A Monday; two weeks of loads cover every weekday on both sides of the weekends.
    private static readonly DateTimeOffset Monday = new(2027, 3, 1, 0, 0, 0, TimeSpan.Zero);

    public static TheoryData<DateTimeOffset> Loads =>
        [.. Enumerable.Range(0, 7).SelectMany(day => new[] { 0.1, 8.5, 13, 23.9 }.Select(hour => Monday.AddDays(day).AddHours(hour)))];

    private static SampleDataSet DataAt(DateTimeOffset now)
    {
        var data = new SampleDataSet("https://idp.example.test", now);
        foreach (var person in new[] { "user", "agent", "lead", "manager", "cab", "nina", "omar", "ella", "grace", "marek", "yuki", "raj", "viktor", "chloe", "elena", "lucas" })
        {
            data.Add(SampleDataSet.Kinds.Person, person, Guid.NewGuid());
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Loads))]
    public void Every_ticket_is_raised_before_the_load_and_its_steps_follow_in_order(DateTimeOffset now)
    {
        var tickets = ServiceDeskSampleData.Tickets(DataAt(now));

        Assert.Equal(tickets.Count, tickets.Select(t => t.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.All(tickets, t =>
        {
            Assert.True(t.Raised <= now, t.Key);
            DateTimeOffset[] times = [t.Raised, .. t.Steps.Select(s => s.At)];
            Assert.True(times.SequenceEqual(times.Order()), $"{t.Key}: {string.Join(", ", times)}");
            Assert.NotEmpty(t.Description);
        });
        Assert.All(SampleCatalogRequests.All(DataAt(now)), r => Assert.True(r.Submitted <= now, r.Key));
    }

    [Theory]
    [MemberData(nameof(Loads))]
    public void Changes_are_approved_before_their_window_and_done_within_it(DateTimeOffset now)
    {
        var changes = ServiceDeskSampleData.Tickets(DataAt(now)).Where(t => t.TypeKey == "change");

        Assert.All(changes, c =>
        {
            var (start, end) = (At(c, "plannedStartAt"), At(c, "plannedEndAt"));
            Assert.All(c.Steps.OfType<SampleDecision>(), d => Assert.True(d.At <= start, $"{c.Key}: decided {d.At}, starts {start}"));
            Assert.All(c.Steps.OfType<SampleEdit>().Where(e => e.Patch["status"]?.GetValue<string>() is "in_progress" or "resolved"), e => Assert.InRange(e.At, start, end));
            Assert.Equal(c.Fields["changeType"]!.GetValue<string>() != "standard", c.Steps.OfType<SampleApprovalRequest>().Any());
        });
    }

    [Theory]
    [MemberData(nameof(Loads))]
    public void What_caused_or_fixed_something_fits_when_it_happened(DateTimeOffset now)
    {
        var raised = ServiceDeskSampleData.Tickets(DataAt(now)).ToDictionary(t => t.Key, StringComparer.Ordinal);

        Assert.All(ServiceDeskSampleData.Relations.Where(r => r.Kind == Domain.WorkItemRelationKind.FixedBy), r =>
            Assert.True(raised[r.Source].Raised <= raised[r.Target].Raised, $"{r.Target} was raised before {r.Source}, which it fixes."));
    }

    [Theory]
    [InlineData("2027-03-01T09:00Z", 4, "2027-03-01T13:00Z")]
    [InlineData("2027-03-01T17:00Z", 2, "2027-03-02T09:00Z")]
    [InlineData("2027-03-05T17:00Z", 2, "2027-03-08T09:00Z")]
    [InlineData("2027-03-06T12:00Z", 1, "2027-03-08T09:00Z")]
    [InlineData("2027-03-01T05:00Z", 11, "2027-03-02T09:00Z")]
    public void Working_hours_skip_nights_and_weekends(string from, double hours, string expected) =>
        Assert.Equal(DateTimeOffset.Parse(expected, null), SampleHours.AddWorking(DateTimeOffset.Parse(from, null), hours));

    private static DateTimeOffset At(SampleTicket ticket, string field) => DateTimeOffset.Parse(ticket.Fields[field]!.GetValue<string>(), null);
}
