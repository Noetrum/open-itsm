using Noetrum.Modules.ServiceDesk.Application;

namespace Noetrum.Modules.ServiceDesk.OData;

/// <summary>A column of the WorkItems feed.</summary>
/// <param name="Type">Its Edm type.</param>
/// <param name="Read">Its value for an item.</param>
/// <param name="FilterField">The list's filter field behind it; null when it can't be filtered on.</param>
/// <param name="SortField">The list's sort field behind it; null when it can't be sorted by.</param>
/// <param name="Required">Whether every item has a value.</param>
internal sealed record ODataColumn(string Name, string Type, Func<WorkItemDto, object?> Read, string? FilterField = null, string? SortField = null, bool Required = false)
{
    public const string Text = "Edm.String";
    public const string Number = "Edm.Int32";
    public const string Flag = "Edm.Boolean";
    public const string Time = "Edm.DateTimeOffset";
    public const string Identifier = "Edm.Guid";

    /// <summary>
    /// Every column. Free text people write to each other (descriptions, notes, plans) and custom fields are left out:
    /// a report is copied and shared more widely than the tickets behind it.
    /// </summary>
    public static readonly IReadOnlyList<ODataColumn> All =
    [
        new("Id", Identifier, w => w.Id, Required: true),
        new("Number", Text, w => w.Number, Required: true),
        new("TypeKey", Text, w => w.TypeKey, "typeKey", "typeKey", Required: true),
        new("CoreTypeKey", Text, w => w.CoreTypeKey, "coreTypeKey", Required: true),
        new("Title", Text, w => w.Title, "title", "title", Required: true),
        new("Status", Text, w => w.Status, "status", Required: true),
        new("StatusLabel", Text, w => w.StatusLabel, Required: true),
        new("State", Text, w => w.StateCategory.ToString(), "stateCategory", Required: true),
        new("Priority", Number, w => w.Priority, "priority", "priority", Required: true),
        new("GroupId", Identifier, w => w.AssignmentGroup?.Id, "assignmentGroupId"),
        new("GroupKey", Text, w => w.AssignmentGroup?.Key),
        new("GroupName", Text, w => w.AssignmentGroup?.Name),
        new("AssigneeId", Identifier, w => w.Assignee?.Id, "assigneeId"),
        new("AssigneeName", Text, w => w.Assignee?.DisplayName),
        new("RequesterId", Identifier, w => w.Requester.Id, "requesterId", Required: true),
        new("RequesterName", Text, w => w.Requester.DisplayName, Required: true),
        new("CreatedAt", Time, w => w.CreatedAt, "createdAt", "createdAt", Required: true),
        new("UpdatedAt", Time, w => w.UpdatedAt, "updatedAt", "updatedAt", Required: true),
        new("ResolvedAt", Time, w => w.ResolvedAt, "resolvedAt"),
        new("ClosedAt", Time, w => w.ClosedAt, "closedAt"),
        new("Category", Text, w => w.Itil?.Category, "category"),
        new("Subcategory", Text, w => w.Itil?.Subcategory, "subcategory"),
        new("Channel", Text, w => w.Itil?.Channel, "channel"),
        new("Severity", Number, w => w.Itil?.Severity, "severity"),
        new("Impact", Number, w => w.Itil?.Impact, "impact"),
        new("Urgency", Number, w => w.Itil?.Urgency, "urgency"),
        new("MajorIncident", Flag, w => w.Itil?.MajorIncident, "majorIncident"),
        new("ResolutionCode", Text, w => w.Itil?.ResolutionCode, "resolutionCode"),
        new("DueAt", Time, w => w.Itil?.DueAt, "dueAt"),
        new("KnownError", Flag, w => w.Itil?.KnownError, "knownError"),
        new("ChangeType", Text, w => w.Itil?.ChangeType, "changeType"),
        new("Risk", Number, w => w.Itil?.Risk, "risk"),
        new("PlannedStartAt", Time, w => w.Itil?.PlannedStartAt, "plannedStartAt"),
        new("PlannedEndAt", Time, w => w.Itil?.PlannedEndAt, "plannedEndAt"),
    ];

    private static readonly Dictionary<string, ODataColumn> ByName = All.ToDictionary(c => c.Name, StringComparer.Ordinal);

    public static ODataColumn Find(string name) =>
        ByName.GetValueOrDefault(name) ?? throw ODataException.Invalid($"There's no column '{name}'. Column names are case-sensitive.");
}
