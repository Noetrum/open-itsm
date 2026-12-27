using System.Globalization;
using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>Something that happens to a sample ticket after it's raised. Steps later than the load haven't happened yet and are left out.</summary>
internal abstract record SampleStep(DateTimeOffset At);

/// <param name="Patch">A merge patch, as automation sends.</param>
internal sealed record SampleEdit(DateTimeOffset At, JsonObject Patch) : SampleStep(At);

internal sealed record SampleNote(DateTimeOffset At, string Visibility, string Body) : SampleStep(At);

/// <summary>The requester asks for approval under the policy that covers the ticket.</summary>
internal sealed record SampleApprovalRequest(DateTimeOffset At, string? Comment = null) : SampleStep(At);

/// <summary>One of the current stage's approvers decides it.</summary>
internal sealed record SampleDecision(DateTimeOffset At, ApprovalVerdict Verdict, string? Comment = null) : SampleStep(At);

/// <param name="Assignee">Who has it from the start; usually nobody, until a step picks it up.</param>
/// <param name="Fields">Built-in ITIL fields.</param>
internal sealed record SampleTicket(
    string Key, string TypeKey, string Title, string Description, string Requester, int Priority, string Group, string? Assignee,
    DateTimeOffset Raised, JsonObject Fields, IReadOnlyList<SampleStep> Steps)
{
    /// <summary>Keys of the sample configuration items it's about.</summary>
    public IReadOnlyList<string> Affects { get; init; } = [];
}

/// <summary>When things happen in the sample organisation: people work Monday to Friday, 08:00 to 18:00 UTC, as its service level calendar says.</summary>
internal static class SampleHours
{
    private const int Opens = 8;
    private const int Closes = 18;

    /// <summary>A whole hour (UTC) some days from when loading started.</summary>
    public static DateTimeOffset At(SampleDataSet data, int days, double hour) =>
        new DateTimeOffset(data.Now.UtcDateTime.Date, TimeSpan.Zero).AddDays(days).AddHours(hour);

    /// <summary>As <see cref="At"/>, on the Friday before when that falls in a weekend.</summary>
    public static DateTimeOffset Workday(SampleDataSet data, int days, double hour)
    {
        var at = At(data, days, hour);
        return at.DayOfWeek switch
        {
            DayOfWeek.Saturday => at.AddDays(-1),
            DayOfWeek.Sunday => at.AddDays(-2),
            _ => at,
        };
    }

    /// <summary>As <see cref="At"/>, on the Monday after when that falls in a weekend: for what follows from something earlier.</summary>
    public static DateTimeOffset NextWorkday(SampleDataSet data, int days, double hour)
    {
        var at = At(data, days, hour);
        return at.DayOfWeek switch
        {
            DayOfWeek.Saturday => at.AddDays(2),
            DayOfWeek.Sunday => at.AddDays(1),
            _ => at,
        };
    }

    /// <summary>The moment that many working hours later.</summary>
    public static DateTimeOffset AddWorking(DateTimeOffset from, double hours)
    {
        var at = from;
        var left = TimeSpan.FromHours(hours);
        while (true)
        {
            var day = new DateTimeOffset(at.UtcDateTime.Date, TimeSpan.Zero);
            var (opens, closes) = (day.AddHours(Opens), day.AddHours(Closes));
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || at >= closes)
            {
                at = day.AddDays(1).AddHours(Opens);
                continue;
            }

            at = at < opens ? opens : at;
            if (at + left <= closes)
            {
                return at + left;
            }

            left -= closes - at;
            at = closes;
        }
    }

    public static string Iso(DateTimeOffset at) => at.ToString("O", CultureInfo.InvariantCulture);
}

/// <summary>Builds the parts sample tickets share.</summary>
internal static class SampleFields
{
    /// <summary>Who works for each team. People's sample data has the same members, and assigning anyone else is refused.</summary>
    private static readonly Dictionary<string, string[]> Teams = new(StringComparer.Ordinal)
    {
        ["service-desk"] = ["agent", "omar", "ella", "nina"],
        ["network"] = ["omar", "yuki", "marek"],
        ["server-team"] = ["viktor", "raj", "nina", "agent"],
        ["applications"] = ["elena", "agent", "chloe", "nina"],
    };

    /// <summary>A member of the team, in turn; never the person who asked.</summary>
    public static string Member(string group, int turn, string requester)
    {
        var members = Teams[group];
        var member = members[turn % members.Length];
        return member == requester ? members[(turn + 1) % members.Length] : member;
    }

    public static JsonObject With(this JsonObject patch, string key, JsonNode? value)
    {
        patch[key] = value;
        return patch;
    }

    public static JsonObject Status(string status) => new() { ["status"] = status };

    public static JsonObject Start(SampleDataSet data, string assignee) =>
        Status("in_progress").With("assigneeId", data.Get(SampleDataSet.Kinds.Person, assignee).ToString());

    public static JsonObject End(string code, string notes, string status = "resolved") =>
        Status(status).With("resolutionCode", code).With("resolutionNotes", notes);

    public static JsonObject Itil(string category, string? subcategory, string channel, int impact, int urgency) =>
        new() { ["category"] = category, ["subcategory"] = subcategory, ["channel"] = channel, ["impact"] = impact, ["urgency"] = urgency };
}
