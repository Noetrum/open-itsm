using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Sla.Application;
using Noetrum.Persistence.Auditing;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.Sla.Data;

/// <summary>Sample service levels: two calendars, and targets by priority for incidents and for service requests.</summary>
internal sealed class SlaSampleData(SlaDbContext db, SlaCalendarService calendars, SlaPolicyService policies) : ISampleDataLoader
{
    private const string AlwaysOpen = "always_open";
    private const string OfficeHours = "office_hours";

    internal static readonly CreateSlaCalendarRequest[] Calendars =
    [
        new(AlwaysOpen, "24x7", "UTC", AlwaysOpen: true, Description: "Every minute counts. For critical incidents."),
        new(OfficeHours, "Office hours", "UTC", Hours: [.. Enumerable.Range(1, 5).Select(day => new WorkingHoursDto((DayOfWeek)day, "08:00", "18:00"))],
            Description: "Monday to Friday, 08:00 to 18:00."),
    ];

    internal static readonly CreateSlaPolicyRequest[] Policies =
    [
        new("incident_critical", "Critical incidents", "incident", AlwaysOpen, ResponseMinutes: 15, ResolutionMinutes: 4 * 60, Priority("==", 1), "Priority 1, around the clock.", Order: 10),
        new("incident_high", "High priority incidents", "incident", OfficeHours, ResponseMinutes: 60, ResolutionMinutes: 10 * 60, Priority("==", 2), "Priority 2: one working day.", Order: 20),
        new("incident_standard", "Other incidents", "incident", OfficeHours, ResponseMinutes: 4 * 60, ResolutionMinutes: 30 * 60, Condition: null, "Three working days.", Order: 30),
        new("request_standard", "Service requests", "service_request", OfficeHours, ResponseMinutes: 8 * 60, ResolutionMinutes: 50 * 60, Condition: null, "Five working days.", Order: 40),
    ];

    // Before the tickets, whose timers start under the policies that exist when their events are handled.
    public int Order => 25;

    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => db.Policies.AnyAsync(cancellationToken);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        using var actor = AuditActorScope.Begin(AuditActor.Automation(SampleDataSet.ActorName));
        foreach (var calendar in Calendars)
        {
            // An administrator may already have made a calendar with this key: use it.
            if (await calendars.GetAsync(calendar.Key, cancellationToken) is null)
            {
                SampleDataSet.Check(calendar.Key, (await calendars.CreateAsync(calendar, cancellationToken)).Error?.Errors);
            }
        }

        foreach (var policy in Policies)
        {
            SampleDataSet.Check(policy.Key, (await policies.CreateAsync(policy, cancellationToken)).Error?.Errors);
        }
    }

    private static JsonObject Priority(string comparison, int priority) =>
        new() { [comparison] = new JsonArray(new JsonObject { ["var"] = "priority" }, priority) };
}
