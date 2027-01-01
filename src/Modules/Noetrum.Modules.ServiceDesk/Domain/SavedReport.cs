using System.Text.Json.Serialization;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>What a report shows about the tickets it covers.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReportMeasure>))]
public enum ReportMeasure
{
    /// <summary>How many there are.</summary>
    Tickets,

    /// <summary>The mean time from creation to resolution, in hours.</summary>
    HoursToResolve,

    /// <summary>Time people logged on them, in minutes.</summary>
    TimeSpent,

    /// <summary>The mean rating requesters gave, 1 to 5.</summary>
    Rating,
}

[JsonConverter(typeof(JsonStringEnumConverter<ReportDate>))]
public enum ReportDate
{
    Created,
    Resolved,
}

[JsonConverter(typeof(JsonStringEnumConverter<ReportInterval>))]
public enum ReportInterval
{
    Day,
    Week,
    Month,
}

[JsonConverter(typeof(JsonStringEnumConverter<ReportForm>))]
public enum ReportForm
{
    /// <summary>A bar for each value of a field, or upright ones over time.</summary>
    Bars,
    Lines,
    Number,
    Table,

    /// <summary>An upright bar for each value of a field.</summary>
    Columns,

    /// <summary>The share of each value of a field, for measures that add up.</summary>
    Pie,
}

/// <summary>What a report counts and how it's shown. It holds no figures: those are worked out for whoever opens it, over what they can see.</summary>
/// <param name="Filter">JSON Logic, as for the work item list; <c>true</c> for everything.</param>
/// <param name="Days">Only this many days up to today; null for any time.</param>
/// <param name="On">Which date of a ticket has to be in those days, when counting tickets. The other measures go by when it was resolved, worked on or rated.</param>
/// <param name="GroupBy">The field the figures are broken down by; null for none.</param>
/// <param name="Interval">Shows them over time instead, by day, week or month.</param>
/// <param name="SplitBy">A second field, one series for each of its values. Only when counting tickets.</param>
public sealed record ReportDefinition(
    ReportMeasure Measure, string Filter, int? Days, ReportDate On, string? GroupBy, ReportInterval? Interval, string? SplitBy, ReportForm Form)
{
    public const int MaxDays = 1096;
    public const int MaxIntervals = 62;
}

/// <summary>Something a person made that only they see, until they share it with everyone who can see reports or with some roles.</summary>
public interface IShareable
{
    Guid OwnerId { get; }

    bool IsShared { get; }

    /// <summary>When shared: only with holders of these roles; empty for everyone.</summary>
    IReadOnlyList<string> Roles { get; }
}

/// <summary>A report someone put together and saved.</summary>
[Audited("servicedesk.saved_report")]
public sealed class SavedReport(Guid id, Guid ownerId, DateTimeOffset createdAt) : IShareable
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;
    public const int MaxPerOwner = 100;
    public const int MaxShared = 300;
    public const int MaxRoles = 20;

    public Guid Id { get; private init; } = id;

    public Guid OwnerId { get; private init; } = ownerId;

    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public ReportDefinition Definition { get; private set; } = new(ReportMeasure.Tickets, "true", null, ReportDate.Created, null, null, null, ReportForm.Number);

    public bool IsShared { get; private set; }

    public IReadOnlyList<string> Roles { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    public DateTimeOffset UpdatedAt { get; private set; } = createdAt;

    public ulong Version { get; private set; }

    public void Replace(string name, string? description, ReportDefinition definition, bool isShared, IReadOnlyList<string> roles, DateTimeOffset now) =>
        (Name, Description, Definition, IsShared, Roles, UpdatedAt) = (name, description, definition, isShared, isShared ? roles : [], now);
}

/// <param name="IsWide">Takes the whole width of the dashboard rather than half.</param>
public sealed record DashboardTile(Guid ReportId, bool IsWide);

/// <summary>Reports shown together on one page, in order.</summary>
[Audited("servicedesk.dashboard")]
public sealed class Dashboard(Guid id, Guid ownerId, DateTimeOffset createdAt) : IShareable
{
    public const int MaxPerOwner = 20;
    public const int MaxTiles = 12;

    public Guid Id { get; private init; } = id;

    public Guid OwnerId { get; private init; } = ownerId;

    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public List<DashboardTile> Tiles { get; private set; } = [];

    public bool IsShared { get; private set; }

    public IReadOnlyList<string> Roles { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    public DateTimeOffset UpdatedAt { get; private set; } = createdAt;

    public ulong Version { get; private set; }

    public void Replace(string name, string? description, IReadOnlyList<DashboardTile> tiles, bool isShared, IReadOnlyList<string> roles, DateTimeOffset now) =>
        (Name, Description, Tiles, IsShared, Roles, UpdatedAt) = (name, description, [.. tiles], isShared, isShared ? roles : [], now);
}
