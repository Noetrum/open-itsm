using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Sla.Domain;

/// <summary>
/// When business time passes: weekly working hours in an IANA time zone, minus holidays, or always (24x7). SLA
/// targets are measured on a calendar.
/// </summary>
[Audited("sla.calendar")]
public sealed class SlaCalendar
{
    public SlaCalendar(Guid id, string key, string name, string timeZone)
    {
        Id = id;
        Key = key;
        Name = name;
        TimeZone = timeZone;
    }

    public Guid Id { get; private init; }

    public string Key { get; private init; }

    public string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>IANA time zone id, e.g. <c>Europe/London</c>.</summary>
    public string TimeZone { get; set; }

    /// <summary>Every minute counts (24x7); <see cref="Hours"/> and <see cref="Holidays"/> are then empty.</summary>
    public bool AlwaysOpen { get; set; }

    /// <summary>Working intervals: a JSON array of <c>{ "day": "Monday", "start": "09:00", "end": "17:30" }</c>.</summary>
    public JsonNode Hours { get; set; } = new JsonArray();

    /// <summary>Closed days: a JSON array of <c>{ "date": "2026-12-25", "name": "Christmas Day" }</c>.</summary>
    public JsonNode Holidays { get; set; } = new JsonArray();

    [AuditIgnore]
    public ulong Version { get; private set; }
}
