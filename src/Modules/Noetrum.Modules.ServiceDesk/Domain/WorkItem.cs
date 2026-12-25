using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Auditing;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>
/// One row of the work item family: incidents, requests, problems, changes, tasks and every
/// admin-derived type. Core fields are columns; admin-defined fields live in <see cref="Ext"/>.
/// </summary>
/// <remarks>People and groups are ids from the People module; no cross-schema foreign keys.</remarks>
[Audited("servicedesk.work_item")]
public sealed class WorkItem
{
    public const int TitleMaxLength = 200;
    public const int DescriptionMaxLength = 32_000;
    public const int MinPriority = 1;
    public const int MaxPriority = 5;
    public const int DefaultPriority = 3;

    // EF binds this constructor too: parameter names match the mapped properties.
    private WorkItem(Guid id, string typeKey, string coreTypeKey, string title, string? description, int priority,
        Guid requesterId, Guid createdById, DateTimeOffset createdAt, JsonObject ext, string status, StateCategory stateCategory)
    {
        Id = id;
        TypeKey = typeKey;
        CoreTypeKey = coreTypeKey;
        Title = title;
        Description = description;
        Priority = priority;
        RequesterId = requesterId;
        CreatedById = createdById;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
        Ext = ext;
        Status = status;
        StateCategory = stateCategory;
    }

    public Guid Id { get; private init; }

    /// <summary>Human-friendly sequence number assigned by the database on insert.</summary>
    [AuditIgnore]
    public long Number { get; private init; }

    public string TypeKey { get; private init; }

    /// <summary>The nearest code-defined type in <see cref="TypeKey"/>'s lineage (e.g. <c>incident</c>).</summary>
    public string CoreTypeKey { get; private init; }

    public string Title { get; private set; }

    public string? Description { get; private set; }

    public string Status { get; private set; }

    public StateCategory StateCategory { get; private set; }

    public int Priority { get; private set; }

    public Guid RequesterId { get; private init; }

    public Guid CreatedById { get; private init; }

    public Guid? AssigneeId { get; private set; }

    public Guid? AssignmentGroupId { get; private set; }

    public DateTimeOffset CreatedAt { get; private init; }

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public JsonObject Ext { get; private set; }

    /// <summary>Postgres <c>xmin</c>; the optimistic concurrency token behind ETag / If-Match.</summary>
    [AuditIgnore]
    public uint Version { get; private set; }

    /// <param name="status">The type's initial status; the caller takes it and its category from the type's lifecycle.</param>
    public static WorkItem Create(Guid id, string typeKey, string coreTypeKey, string title, string? description, int priority,
        Guid requesterId, Guid createdById, DateTimeOffset now, JsonObject? ext, string status, StateCategory stateCategory) =>
        new(id, typeKey, coreTypeKey, title, description, priority, requesterId, createdById, now, ext ?? [], status, stateCategory);

    public void SetTitle(string title) => Title = title;

    public void SetDescription(string? description) => Description = description;

    public void SetPriority(int priority) => Priority = priority;

    public void SetExt(JsonObject ext) => Ext = ext;

    public void Assign(Guid? assignmentGroupId, Guid? assigneeId)
    {
        AssignmentGroupId = assignmentGroupId;
        AssigneeId = assigneeId;
    }

    /// <summary>
    /// Moves to <paramref name="status"/>. The caller has already checked the transition against the type's
    /// lifecycle and passes the status's category from it.
    /// </summary>
    public void SetStatus(string status, StateCategory category, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        if (!Enum.IsDefined(category))
        {
            throw new ArgumentOutOfRangeException(nameof(category), category, "Unknown state category.");
        }

        Status = status;
        StateCategory = category;

        // Reopening clears the resolution so SLA and reporting see the item as open again.
        ResolvedAt = category is StateCategory.Resolved or StateCategory.Closed ? ResolvedAt ?? now : null;
        ClosedAt = category == StateCategory.Closed ? now : null;
    }

    public void Touch(DateTimeOffset now) => UpdatedAt = now;

    public static string NumberPrefix(string coreTypeKey) => coreTypeKey switch
    {
        "incident" => "INC",
        "service_request" => "REQ",
        "problem" => "PRB",
        "change" => "CHG",
        "task" => "TSK",
        _ => "WI",
    };

    public static string FormatNumber(string coreTypeKey, long number) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{NumberPrefix(coreTypeKey)}{number:D6}");
}
