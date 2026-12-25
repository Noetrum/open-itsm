using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Create, read and update work items. Endpoint policies check the permission exists; this
/// service enforces its scope on every record (row-level security) and the assignment rules.
/// </summary>
public sealed partial class WorkItemService(
    ServiceDeskDbContext db,
    ICurrentCaller currentCaller,
    ITypeSchemaService schemas,
    TimeProvider timeProvider,
    ILogger<WorkItemService> logger)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 100;

    private static readonly string[] PatchableFields = ["title", "description", "priority", "status", "assignmentGroup", "assignee", "ext"];
    private static readonly string[] ReadOnlyFields =
        ["id", "number", "typeKey", "coreTypeKey", "stateCategory", "requester", "createdBy", "createdAt", "updatedAt", "resolvedAt", "closedAt"];

    public async Task<WorkItemResult<VersionedWorkItem>> CreateAsync(CreateWorkItemRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var caller = await currentCaller.GetAsync(cancellationToken);
        if (caller.Subject is null)
        {
            return WorkItemError.Forbidden("The caller's token has no subject.");
        }

        var requester = string.IsNullOrWhiteSpace(request.Requester) ? caller.Subject : request.Requester.Trim();
        if (!string.Equals(requester, caller.Subject, StringComparison.Ordinal) && !caller.Permissions.Has(CorePermissions.WorkItemsCreateOnBehalf))
        {
            LogDenied(logger, "create_on_behalf", null);
            return WorkItemError.Forbidden("Creating a work item for someone else requires workitems.create_on_behalf.");
        }

        var group = NullIfBlank(request.AssignmentGroup);
        var assignee = NullIfBlank(request.Assignee);
        if ((group is not null || assignee is not null) && !WorkItemAccess.CanAssign(caller, current: null, group, assignee))
        {
            LogDenied(logger, "assign", null);
            return WorkItemError.Forbidden("You may not assign work items to that group or person.");
        }

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var title = ValidateTitle(request.Title, errors);
        ValidateDescription(request.Description, errors);
        var priority = request.Priority ?? WorkItem.DefaultPriority;
        ValidatePriority(priority, errors);
        ValidateSubject("requester", requester, errors);
        ValidateSubject("assignmentGroup", group, errors);
        ValidateSubject("assignee", assignee, errors);

        var type = await ResolveTypeAsync(request.TypeKey, errors, cancellationToken);
        if (errors.Count > 0 || type is null)
        {
            return Invalid(errors);
        }

        var now = timeProvider.GetUtcNow();
        var item = WorkItem.Create(Guid.CreateVersion7(now), type.Key, type.CoreTypeKey, title!, NullIfBlank(request.Description),
            priority, requester, caller.Subject, now, request.Ext?.DeepClone().AsObject());
        item.Assign(group, assignee);

        var metadataErrors = await schemas.ValidateAsync(type.Key, ToRecord(item), previous: null, cancellationToken);
        if (metadataErrors.Count > 0)
        {
            return Invalid(metadataErrors);
        }

        db.WorkItems.Add(item);
        await db.SaveChangesAsync(cancellationToken);
        LogCreated(logger, item.Id, item.TypeKey);
        return new VersionedWorkItem(ToDto(item), item.Version);
    }

    public async Task<WorkItemResult<VersionedWorkItem>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var caller = await currentCaller.GetAsync(cancellationToken);
        var item = await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(caller, CorePermissions.WorkItemsRead))
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken);

        return item is null ? WorkItemError.NotFound : new VersionedWorkItem(ToDto(item), item.Version);
    }

    public async Task<WorkItemResult<WorkItemPage>> ListAsync(WorkItemQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? DefaultPageSize;
        if (limit is < 1 or > MaxPageSize)
        {
            return WorkItemError.Invalid("limit", $"Limit must be between 1 and {MaxPageSize}.");
        }

        var caller = await currentCaller.GetAsync(cancellationToken);
        var items = db.WorkItems.AsNoTracking().Where(WorkItemAccess.Filter(caller, CorePermissions.WorkItemsRead));

        if (!string.IsNullOrEmpty(query.TypeKey))
        {
            items = items.Where(w => w.TypeKey == query.TypeKey);
        }

        if (!string.IsNullOrEmpty(query.CoreType))
        {
            items = items.Where(w => w.CoreTypeKey == query.CoreType);
        }

        if (!string.IsNullOrEmpty(query.Status))
        {
            items = items.Where(w => w.Status == query.Status);
        }

        if (query.Before is { } before)
        {
            // UUIDv7 ids sort by creation time, so the id doubles as a stable keyset cursor.
            items = items.Where(w => w.Id.CompareTo(before) < 0);
        }

        var page = await items
            .OrderByDescending(w => w.Id)
            .Take(limit + 1)
            .Select(w => new WorkItemDto(
                w.Id, WorkItem.FormatNumber(w.CoreTypeKey, w.Number), w.TypeKey, w.CoreTypeKey, w.Title, w.Description,
                w.Status, w.StateCategory, w.Priority, w.RequesterSubject, w.CreatedBySubject, w.AssignmentGroup,
                w.AssigneeSubject, w.CreatedAt, w.UpdatedAt, w.ResolvedAt, w.ClosedAt, w.Ext))
            .ToListAsync(cancellationToken);

        var hasMore = page.Count > limit;
        if (hasMore)
        {
            page.RemoveAt(page.Count - 1);
        }

        return new WorkItemPage(page, hasMore ? page[^1].Id : null);
    }

    /// <summary>Applies a JSON Merge Patch. <paramref name="ifMatch"/> must carry the ETag from the caller's last read.</summary>
    public async Task<WorkItemResult<VersionedWorkItem>> UpdateAsync(Guid id, JsonObject patch, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(patch);
        var caller = await currentCaller.GetAsync(cancellationToken);

        // Items the caller can't read are reported as missing so their existence isn't revealed.
        var item = await db.WorkItems
            .Where(WorkItemAccess.Filter(caller, CorePermissions.WorkItemsRead))
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        if (!WorkItemAccess.Allows(caller, CorePermissions.WorkItemsUpdate, item))
        {
            LogDenied(logger, "update", id);
            return WorkItemError.Forbidden("You may view this work item but not change it.");
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return WorkItemError.PreconditionRequired;
        }

        if (!TryParseETag(ifMatch, out var expectedVersion) || expectedVersion != item.Version)
        {
            LogConflict(logger, id);
            return WorkItemError.PreconditionFailed;
        }

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var changes = ParsePatch(patch, errors);
        if (errors.Count > 0)
        {
            return Invalid(errors);
        }

        var group = changes.AssignmentGroup.IsSet ? changes.AssignmentGroup.Value : item.AssignmentGroup;
        var assignee = changes.Assignee.IsSet ? changes.Assignee.Value : item.AssigneeSubject;
        var assignmentChanged = !string.Equals(group, item.AssignmentGroup, StringComparison.Ordinal) ||
            !string.Equals(assignee, item.AssigneeSubject, StringComparison.Ordinal);
        if (assignmentChanged && !WorkItemAccess.CanAssign(caller, item, group, assignee))
        {
            LogDenied(logger, "assign", id);
            return WorkItemError.Forbidden("You may not assign this work item to that group or person.");
        }

        if (changes.Status is { } status && !string.Equals(status, item.Status, StringComparison.Ordinal))
        {
            if (!WorkItemLifecycle.TryGetCategory(status, out _))
            {
                return WorkItemError.Invalid("status", $"Unknown status '{status}'. Valid: {string.Join(", ", WorkItemLifecycle.Statuses)}.");
            }

            if (!WorkItemLifecycle.CanTransition(item.Status, status))
            {
                var allowed = WorkItemLifecycle.NextStatuses(item.Status);
                return WorkItemError.Invalid("status", allowed.Count == 0
                    ? $"'{item.Status}' is final; the work item can't change status."
                    : $"Can't move from '{item.Status}' to '{status}'. Allowed: {string.Join(", ", allowed)}.");
            }
        }

        var previous = ToRecord(item);
        var now = timeProvider.GetUtcNow();
        ApplyChanges(item, changes, group, assignee, now);

        var entry = db.Entry(item);
        var modified = entry.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).ToList();
        if (modified.Count == 0)
        {
            return new VersionedWorkItem(ToDto(item), item.Version);
        }

        var metadataErrors = await schemas.ValidateAsync(item.TypeKey, ToRecord(item), previous, cancellationToken);
        if (metadataErrors.Count > 0)
        {
            return Invalid(metadataErrors);
        }

        item.Touch(now);

        // The UPDATE carries "WHERE xmin = <If-Match>", so a write that lands between our read and
        // this save is detected by the database rather than silently overwritten.
        entry.Property(w => w.Version).OriginalValue = expectedVersion;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            LogConflict(logger, id);
            return WorkItemError.PreconditionFailed;
        }

        LogUpdated(logger, id, modified);
        return new VersionedWorkItem(ToDto(item), item.Version);
    }

    public static string FormatETag(uint version) => string.Create(CultureInfo.InvariantCulture, $"\"{version}\"");

    /// <summary>Accepts one strong entity tag. <c>*</c>, lists and weak tags are rejected so every write is conditional on a specific version.</summary>
    public static bool TryParseETag(string value, out uint version)
    {
        version = 0;
        var trimmed = value.Trim();
        return trimmed.Length >= 3 && trimmed[0] == '"' && trimmed[^1] == '"' &&
            uint.TryParse(trimmed.AsSpan(1, trimmed.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out version);
    }

    internal static WorkItemDto ToDto(WorkItem w) => new(
        w.Id, WorkItem.FormatNumber(w.CoreTypeKey, w.Number), w.TypeKey, w.CoreTypeKey, w.Title, w.Description,
        w.Status, w.StateCategory, w.Priority, w.RequesterSubject, w.CreatedBySubject, w.AssignmentGroup,
        w.AssigneeSubject, w.CreatedAt, w.UpdatedAt, w.ResolvedAt, w.ClosedAt, (JsonObject)w.Ext.DeepClone());

    /// <summary>The record shape rule conditions see: core fields at the root, admin fields under <c>ext</c>.</summary>
    internal static JsonObject ToRecord(WorkItem w) => new()
    {
        ["typeKey"] = w.TypeKey,
        ["title"] = w.Title,
        ["description"] = w.Description,
        ["status"] = w.Status,
        ["stateCategory"] = w.StateCategory.ToString(),
        ["priority"] = w.Priority,
        ["requester"] = w.RequesterSubject,
        ["assignmentGroup"] = w.AssignmentGroup,
        ["assignee"] = w.AssigneeSubject,
        ["ext"] = w.Ext.DeepClone(),
    };

    private async Task<TypeSchemaInfo?> ResolveTypeAsync(string? typeKey, Dictionary<string, List<string>> errors, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(typeKey))
        {
            AddError(errors, "typeKey", "Type is required.");
            return null;
        }

        var type = await schemas.GetTypeAsync(typeKey, cancellationToken);
        if (type is null)
        {
            AddError(errors, "typeKey", $"Type '{typeKey}' does not exist.");
        }
        else if (type.Family != BaseFamily.WorkItem)
        {
            AddError(errors, "typeKey", $"'{type.Name}' is not a work item type.");
        }
        else if (type.IsAbstract)
        {
            AddError(errors, "typeKey", $"'{type.Name}' is abstract; choose a concrete type.");
        }

        return type;
    }

    private static void ApplyChanges(WorkItem item, PatchChanges changes, string? group, string? assignee, DateTimeOffset now)
    {
        if (changes.Title is { } title && title != item.Title)
        {
            item.SetTitle(title);
        }

        if (changes.Description.IsSet && changes.Description.Value != item.Description)
        {
            item.SetDescription(changes.Description.Value);
        }

        if (changes.Priority is { } priority && priority != item.Priority)
        {
            item.SetPriority(priority);
        }

        if (changes.Status is { } status && status != item.Status)
        {
            item.SetStatus(status, now);
        }

        if (group != item.AssignmentGroup || assignee != item.AssigneeSubject)
        {
            item.Assign(group, assignee);
        }

        if (changes.Ext is { } extPatch)
        {
            var merged = extPatch.Value is null ? [] : JsonMergePatch.Apply(item.Ext, extPatch.Value);
            if (!JsonNode.DeepEquals(merged, item.Ext))
            {
                item.SetExt(merged);
            }
        }
    }

    private static PatchChanges ParsePatch(JsonObject patch, Dictionary<string, List<string>> errors)
    {
        var changes = new PatchChanges();
        foreach (var (key, value) in patch)
        {
            switch (key)
            {
                case "title":
                    changes = changes with { Title = ValidateTitle(ReadString(key, value, errors, allowNull: false), errors) };
                    break;
                case "description":
                    var description = ReadString(key, value, errors, allowNull: true);
                    ValidateDescription(description, errors);
                    changes = changes with { Description = new(NullIfBlank(description)) };
                    break;
                case "priority":
                    if (value is JsonValue number && number.GetValueKind() == JsonValueKind.Number && number.TryGetValue<int>(out var priority))
                    {
                        ValidatePriority(priority, errors);
                        changes = changes with { Priority = priority };
                    }
                    else
                    {
                        AddError(errors, key, "Priority must be a whole number.");
                    }

                    break;
                case "status":
                    changes = changes with { Status = ReadString(key, value, errors, allowNull: false) };
                    break;
                case "assignmentGroup":
                case "assignee":
                    var subject = NullIfBlank(ReadString(key, value, errors, allowNull: true));
                    ValidateSubject(key, subject, errors);
                    changes = key == "assignee" ? changes with { Assignee = new(subject) } : changes with { AssignmentGroup = new(subject) };
                    break;
                case "ext":
                    if (value is null or JsonObject)
                    {
                        changes = changes with { Ext = new Optional<JsonObject?>((JsonObject?)value) };
                    }
                    else
                    {
                        AddError(errors, key, "Extension data must be an object or null.");
                    }

                    break;
                default:
                    AddError(errors, key, ReadOnlyFields.Contains(key, StringComparer.Ordinal)
                        ? $"'{key}' can't be changed."
                        : $"'{key}' isn't a work item field. Patchable fields: {string.Join(", ", PatchableFields)}.");
                    break;
            }
        }

        return changes;
    }

    private static string? ReadString(string key, JsonNode? value, Dictionary<string, List<string>> errors, bool allowNull)
    {
        if (value is null)
        {
            if (!allowNull)
            {
                AddError(errors, key, $"'{key}' can't be null.");
            }

            return null;
        }

        if (value is JsonValue v && v.GetValueKind() == JsonValueKind.String)
        {
            return v.GetValue<string>();
        }

        AddError(errors, key, $"'{key}' must be a string.");
        return null;
    }

    private static string? ValidateTitle(string? title, Dictionary<string, List<string>> errors)
    {
        var trimmed = title?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            AddError(errors, "title", "Title is required.");
        }
        else if (trimmed.Length > WorkItem.TitleMaxLength)
        {
            AddError(errors, "title", $"Title must be at most {WorkItem.TitleMaxLength} characters.");
        }

        return trimmed;
    }

    private static void ValidateDescription(string? description, Dictionary<string, List<string>> errors)
    {
        if (description?.Length > WorkItem.DescriptionMaxLength)
        {
            AddError(errors, "description", $"Description must be at most {WorkItem.DescriptionMaxLength} characters.");
        }
    }

    private static void ValidatePriority(int priority, Dictionary<string, List<string>> errors)
    {
        if (priority is < WorkItem.MinPriority or > WorkItem.MaxPriority)
        {
            AddError(errors, "priority", $"Priority must be between {WorkItem.MinPriority} and {WorkItem.MaxPriority}.");
        }
    }

    private static void ValidateSubject(string field, string? value, Dictionary<string, List<string>> errors)
    {
        if (value?.Length > WorkItem.SubjectMaxLength)
        {
            AddError(errors, field, $"'{field}' must be at most {WorkItem.SubjectMaxLength} characters.");
        }
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void AddError(Dictionary<string, List<string>> errors, string field, string message)
    {
        if (!errors.TryGetValue(field, out var list))
        {
            errors[field] = list = [];
        }

        list.Add(message);
    }

    private static WorkItemError Invalid(Dictionary<string, List<string>> errors) =>
        WorkItemError.Invalid(errors.ToDictionary(e => e.Key, e => e.Value.ToArray(), StringComparer.Ordinal));

    private static WorkItemError Invalid(IReadOnlyList<FieldError> errors) =>
        WorkItemError.Invalid(errors
            .GroupBy(e => e.Path, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray(), StringComparer.Ordinal));

    private readonly record struct Optional<T>(T Value)
    {
        public bool IsSet { get; } = true;
    }

    private sealed record PatchChanges
    {
        public string? Title { get; init; }

        public Optional<string?> Description { get; init; }

        public int? Priority { get; init; }

        public string? Status { get; init; }

        public Optional<string?> AssignmentGroup { get; init; }

        public Optional<string?> Assignee { get; init; }

        public Optional<JsonObject?>? Ext { get; init; }
    }

    [LoggerMessage(EventId = 4000, Level = LogLevel.Information, Message = "Created work item {WorkItemId} of type {TypeKey}")]
    private static partial void LogCreated(ILogger logger, Guid workItemId, string typeKey);

    [LoggerMessage(EventId = 4001, Level = LogLevel.Information, Message = "Updated work item {WorkItemId}: {Fields}")]
    private static partial void LogUpdated(ILogger logger, Guid workItemId, IReadOnlyList<string> fields);

    [LoggerMessage(EventId = 4002, Level = LogLevel.Warning, Message = "Denied {Action} on work item {WorkItemId}")]
    private static partial void LogDenied(ILogger logger, string action, Guid? workItemId);

    [LoggerMessage(EventId = 4003, Level = LogLevel.Information, Message = "Concurrency conflict on work item {WorkItemId}")]
    private static partial void LogConflict(ILogger logger, Guid workItemId);
}
