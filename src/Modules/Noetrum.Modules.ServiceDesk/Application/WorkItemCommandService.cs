using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="Patch">The JSON Merge Patch the action applies (<c>PATCH /api/v1/work-items/{id}</c>).</param>
/// <param name="NoteTemplate">Offered as a note when applying; the person clicking may edit or clear it.</param>
/// <param name="Roles">Keys of the roles that may see and run it; empty for everyone who can update work items.</param>
public sealed record WorkItemCommandDto(
    Guid Id, string Key, string TypeKey, string Name, JsonObject Patch, int Order, bool IsActive, DateTimeOffset UpdatedAt,
    string? NoteTemplate, NoteVisibility NoteVisibility, IReadOnlyList<string> Roles);

public sealed record VersionedWorkItemCommand(WorkItemCommandDto Action, ulong Version);

public sealed record CreateWorkItemCommandRequest(
    string Key, string TypeKey, string Name, JsonObject Patch, int Order = 0, bool IsActive = true,
    string? NoteTemplate = null, NoteVisibility NoteVisibility = NoteVisibility.Internal, IReadOnlyList<string>? Roles = null);

/// <param name="Roles">Omit to keep the roles as they are, so a client that doesn't know them can't open the command to everyone.</param>
public sealed record UpdateWorkItemCommandRequest(
    string TypeKey, string Name, JsonObject Patch, int Order = 0, bool IsActive = true,
    string? NoteTemplate = null, NoteVisibility NoteVisibility = NoteVisibility.Internal, IReadOnlyList<string>? Roles = null);

/// <summary>
/// Commands: Configuration Admins (<c>metadata.manage</c>) define them, and anyone who can update work items
/// lists the active ones their roles include. The patch is only checked for which fields it sets; its values are validated
/// when applied, like any edit, because whether a status or assignee is allowed depends on the item.
/// </summary>
public sealed partial class WorkItemCommandService(
    ServiceDeskDbContext db, ITypeCatalog catalog, IRoleNames roleNames, ICurrentCaller currentCaller, TimeProvider timeProvider, ILogger<WorkItemCommandService> logger)
{
    public const int MaxOrder = 10_000;

    /// <summary>Fields a command may set: what a merge patch accepts, except the title and description a person wrote.</summary>
    public static readonly IReadOnlySet<string> AllowedFields = new HashSet<string>(
        ["priority", "status", "assignmentGroupId", "assigneeId", "ext", .. ItilFields.Paths], StringComparer.Ordinal);

    /// <summary>Fields a bulk update may set: any that an edit can, since the person sees what they're replacing it on.</summary>
    public static readonly IReadOnlySet<string> BulkUpdateFields = new HashSet<string>(["title", "description", .. AllowedFields], StringComparer.Ordinal);

    /// <summary>Room for the longest description and the other fields. Unlike a saved command's patch, it isn't stored.</summary>
    public const int BulkUpdatePatchMaxLength = 64_000;

    public async Task<IReadOnlyList<WorkItemCommandDto>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await db.WorkItemCommands.AsNoTracking().OrderBy(a => a.TypeKey).ThenBy(a => a.Order).ThenBy(a => a.Name).ToListAsync(cancellationToken)).Select(ToDto)];

    /// <summary>The active actions for items of this type: its own and those of the types it derives from, if the caller's roles include them. Null for an unknown type.</summary>
    public async Task<IReadOnlyList<WorkItemCommandDto>?> ListForTypeAsync(string typeKey, CancellationToken cancellationToken)
    {
        var type = (await catalog.ListTypesAsync(cancellationToken)).FirstOrDefault(t => t.Key == typeKey && t.Family == BaseFamily.WorkItem);
        if (type is null)
        {
            return null;
        }

        var lineage = type.Lineage.ToList();
        var actions = await db.WorkItemCommands.AsNoTracking()
            .Where(a => a.IsActive && lineage.Contains(a.TypeKey))
            .OrderBy(a => a.Order).ThenBy(a => a.Name)
            .ToListAsync(cancellationToken);
        return await ForCallerAsync(actions, cancellationToken);
    }

    /// <summary>Every active command the caller's roles include, for running on a list.</summary>
    public async Task<IReadOnlyList<WorkItemCommandDto>> ListMineAsync(CancellationToken cancellationToken) =>
        await ForCallerAsync(
            await db.WorkItemCommands.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.TypeKey).ThenBy(a => a.Order).ThenBy(a => a.Name).ToListAsync(cancellationToken),
            cancellationToken);

    private async Task<IReadOnlyList<WorkItemCommandDto>> ForCallerAsync(List<WorkItemCommand> actions, CancellationToken cancellationToken)
    {
        var roles = (await currentCaller.GetAsync(cancellationToken)).Permissions.RoleKeys;
        return [.. actions.Where(a => a.IsFor(roles)).Select(ToDto)];
    }

    public async Task<IReadOnlyList<RoleName>> ListRolesAsync(CancellationToken cancellationToken) => await roleNames.ListAsync(cancellationToken);

    public async Task<VersionedWorkItemCommand?> GetAsync(string key, CancellationToken cancellationToken) =>
        await db.WorkItemCommands.AsNoTracking().SingleOrDefaultAsync(a => a.Key == key, cancellationToken) is { } action
            ? new VersionedWorkItemCommand(ToDto(action), action.Version)
            : null;

    public async Task<WorkItemResult<VersionedWorkItemCommand>> CreateAsync(CreateWorkItemCommandRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (request.Key is null || !KeyPattern().IsMatch(request.Key))
        {
            errors["key"] = ["Use 2 to 63 lowercase letters, digits and underscores, starting with a letter."];
        }

        await ValidateAsync(request.TypeKey, request.Name, request.Patch, request.Order, request.NoteTemplate, request.NoteVisibility, errors, cancellationToken);
        await ValidateRolesAsync(request.Roles, [], errors, cancellationToken);
        if (errors.Count > 0)
        {
            return WorkItemError.Invalid(errors);
        }

        // Concurrent creates could pass this check together and overshoot by a few; the cap only bounds what's listed.
        if (await db.WorkItemCommands.CountAsync(cancellationToken) >= WorkItemCommand.MaxCount)
        {
            return WorkItemError.Conflict($"There can be at most {WorkItemCommand.MaxCount} commands. Delete one first.");
        }

        var now = timeProvider.GetUtcNow();
        var action = new WorkItemCommand(OrderedIds.Next(now), request.Key!, request.TypeKey, request.Name.Trim(), (JsonObject)(request.Patch?.DeepClone() ?? new JsonObject()), request.Order, now)
        {
            IsActive = request.IsActive,
        };
        action.SetNote(NormalizeNote(request.NoteTemplate), request.NoteVisibility);
        action.SetRoles(request.Roles ?? []);
        db.WorkItemCommands.Add(action);
        if (await SaveAsync(action.Key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogCreated(logger, action.Key, action.TypeKey);
        return new VersionedWorkItemCommand(ToDto(action), action.Version);
    }

    public async Task<WorkItemResult<VersionedWorkItemCommand>> UpdateAsync(string key, UpdateWorkItemCommandRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (action, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        await ValidateAsync(request.TypeKey, request.Name, request.Patch, request.Order, request.NoteTemplate, request.NoteVisibility, errors, cancellationToken);
        await ValidateRolesAsync(request.Roles, action!.Roles, errors, cancellationToken);
        if (errors.Count > 0)
        {
            return WorkItemError.Invalid(errors);
        }

        action!.Replace(request.TypeKey, request.Name.Trim(), (JsonObject)(request.Patch?.DeepClone() ?? new JsonObject()), request.Order, request.IsActive, timeProvider.GetUtcNow());
        action.SetNote(NormalizeNote(request.NoteTemplate), request.NoteVisibility);
        if (request.Roles is { } roles)
        {
            action.SetRoles(roles);
        }

        if (await SaveAsync(key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogUpdated(logger, key, action.TypeKey, action.IsActive);
        return new VersionedWorkItemCommand(ToDto(action), action.Version);
    }

    public async Task<WorkItemError?> DeleteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        var (action, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        db.WorkItemCommands.Remove(action!);
        if (await SaveAsync(key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogDeleted(logger, key);
        return null;
    }

    private async Task<(WorkItemCommand? Action, WorkItemError? Error)> FindForWriteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return (null, WorkItemError.PreconditionRequired);
        }

        var action = await db.WorkItemCommands.SingleOrDefaultAsync(a => a.Key == key, cancellationToken);
        if (action is null)
        {
            return (null, WorkItemError.Missing($"Command '{key}' does not exist."));
        }

        return EntityTag.TryParse(ifMatch, out var expected) && expected == action.Version ? (action, null) : (null, WorkItemError.PreconditionFailed);
    }

    private async Task<WorkItemError?> SaveAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return WorkItemError.PreconditionFailed;
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return WorkItemError.Conflict($"A command with key '{key}' already exists.");
        }
    }

    private static string? NormalizeNote(string? template) => string.IsNullOrWhiteSpace(template) ? null : template.Trim();

    /// <param name="current">Roles the command already has, which may since have been deleted: they match nobody, and don't block other edits.</param>
    private async Task ValidateRolesAsync(IReadOnlyList<string>? roles, IReadOnlyList<string> current, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        if (roles is null || roles.Count == 0)
        {
            return;
        }

        if (roles.Count > WorkItemCommand.MaxRoles)
        {
            errors["roles"] = [$"Choose at most {WorkItemCommand.MaxRoles} roles, or none for everyone who can update work items."];
            return;
        }

        var known = (await roleNames.ListAsync(cancellationToken)).Select(r => r.Key).Concat(current).ToHashSet(StringComparer.Ordinal);
        var unknown = roles.Where(r => r is null || !known.Contains(r)).ToList();
        if (unknown.Count > 0)
        {
            errors["roles"] = [$"There's no role {string.Join(", ", unknown.Select(r => $"'{r}'"))}."];
        }
    }

    private async Task ValidateAsync(
        string? typeKey, string? name, JsonObject? patch, int order, string? noteTemplate, NoteVisibility noteVisibility, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        var note = NormalizeNote(noteTemplate);
        if (note is { Length: > WorkItemCommand.NoteMaxLength })
        {
            errors["noteTemplate"] = [$"The note can be at most {WorkItemCommand.NoteMaxLength} characters."];
        }

        if (!Enum.IsDefined(noteVisibility))
        {
            errors["noteVisibility"] = ["Choose Public (the requester sees it) or Internal."];
        }

        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > WorkItemCommand.NameMaxLength || name.Any(char.IsControl))
        {
            errors["name"] = [$"A name of at most {WorkItemCommand.NameMaxLength} characters, without control characters, is required."];
        }

        if (order is < 0 or > MaxOrder)
        {
            errors["order"] = [$"Order must be between 0 and {MaxOrder}."];
        }

        var types = await catalog.ListTypesAsync(cancellationToken);
        if (typeKey is null || !types.Any(t => t.Key == typeKey && t.Family == BaseFamily.WorkItem))
        {
            errors["typeKey"] = ["Choose a work item type (GET /api/v1/types). Actions apply to it and the types derived from it."];
        }

        if (patch is null || patch.Count == 0)
        {
            // A note-only action (say, "Chased the vendor") is fine; an action that does nothing isn't.
            if (note is null)
            {
                errors["patch"] = ["Set at least one field, or give the action a note."];
            }

            return;
        }

        if (CheckPatch(patch, AllowedFields, "A command") is { } problem)
        {
            errors["patch"] = [problem];
        }
    }

    /// <summary>What's wrong with the fields a patch sets, if anything. Their values are checked against each item.</summary>
    /// <param name="what">What the patch belongs to, to start the message with.</param>
    /// <param name="maxLength">The most characters of JSON.</param>
    internal static string? CheckPatch(JsonObject patch, IReadOnlySet<string> allowed, string what, int maxLength = WorkItemCommand.PatchMaxLength)
    {
        var unknown = patch.Select(p => p.Key).Where(k => !allowed.Contains(k)).ToList();
        if (unknown.Count > 0)
        {
            return $"{what} can't set {string.Join(", ", unknown.Take(5).Select(k => $"'{k}'"))}. It may set: {string.Join(", ", allowed.Order(StringComparer.Ordinal))}.";
        }

        if (patch["ext"] is { } ext && ext is not JsonObject)
        {
            return "'ext' must be an object of extension fields.";
        }

        return patch.ToJsonString(CompactJson).Length > maxLength
            ? $"The patch can be at most {maxLength} characters of JSON."
            : null;
    }

    // Measures what an admin wrote, as the web app does: non-ASCII text isn't inflated to \uXXXX escapes. Only used for length.
    private static readonly JsonSerializerOptions CompactJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static WorkItemCommandDto ToDto(WorkItemCommand a) =>
        new(a.Id, a.Key, a.TypeKey, a.Name, (JsonObject)a.Patch.DeepClone(), a.Order, a.IsActive, a.UpdatedAt, a.NoteTemplate, a.NoteVisibility, a.Roles);

    [GeneratedRegex("^[a-z][a-z0-9_]{1,62}$")]
    private static partial Regex KeyPattern();

    [LoggerMessage(EventId = 4300, Level = LogLevel.Information, Message = "Created command {Key} for {TypeKey}")]
    private static partial void LogCreated(ILogger logger, string key, string typeKey);

    [LoggerMessage(EventId = 4301, Level = LogLevel.Information, Message = "Updated command {Key} for {TypeKey} (active: {IsActive})")]
    private static partial void LogUpdated(ILogger logger, string key, string typeKey, bool isActive);

    [LoggerMessage(EventId = 4302, Level = LogLevel.Information, Message = "Deleted command {Key}")]
    private static partial void LogDeleted(ILogger logger, string key);
}
