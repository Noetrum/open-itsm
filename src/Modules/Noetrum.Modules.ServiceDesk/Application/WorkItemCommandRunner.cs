using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Modules.Settings.Contracts;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="Note">The note to post with the edit, for commands that offer one; omit it for none.</param>
public sealed record RunWorkItemCommandRequest(string? Note = null);

/// <summary>Which items to consider: these ids, or everything the list's <c>filter</c> and <c>q</c> match.</summary>
public sealed record PreviewWorkItemCommandRequest(IReadOnlyList<Guid>? WorkItemIds = null, string? Filter = null, string? Q = null);

/// <param name="Total">How many items were chosen.</param>
/// <param name="Items">Those the command can be run on, newest first.</param>
/// <param name="OtherType">Chosen items the command isn't for, because of their type.</param>
/// <param name="NotAllowed">Chosen items the caller can't change.</param>
public sealed record WorkItemCommandPreview(int Total, IReadOnlyList<WorkItemCommandTarget> Items, int OtherType, int NotAllowed);

public sealed record WorkItemCommandTarget(Guid Id, string Number, string Title);

/// <param name="WorkItemIds">The items to run on, usually those of a preview.</param>
/// <param name="Note">Posted on each item, for commands that offer a note.</param>
public sealed record RunWorkItemCommandOnManyRequest(IReadOnlyList<Guid> WorkItemIds, string? Note = null);

/// <summary>Which items a bulk update would change: these ids, or everything the list's <c>filter</c> and <c>q</c> match.</summary>
/// <param name="TypeKey">Only items of this type and the types derived from it.</param>
public sealed record PreviewWorkItemBulkUpdateRequest(string TypeKey, IReadOnlyList<Guid>? WorkItemIds = null, string? Filter = null, string? Q = null);

/// <param name="TypeKey">Only items of this type and the types derived from it are changed.</param>
/// <param name="WorkItemIds">The items to change, usually those of a preview.</param>
/// <param name="Patch">A JSON Merge Patch, as for editing one item. It may be empty when there's a note.</param>
/// <param name="Note">Posted on each item, as a note by you.</param>
public sealed record WorkItemBulkUpdateRequest(
    string TypeKey, IReadOnlyList<Guid> WorkItemIds, JsonObject? Patch = null, string? Note = null, NoteVisibility NoteVisibility = NoteVisibility.Internal);

[JsonConverter(typeof(JsonStringEnumConverter<WorkItemCommandOutcome>))]
public enum WorkItemCommandOutcome
{
    Applied,
    Skipped,
}

/// <param name="Number">Null when the caller can't read the item.</param>
/// <param name="Reason">Why a skipped item wasn't changed, or what undoing left as it is.</param>
public sealed record WorkItemCommandItemResult(Guid Id, string? Number, WorkItemCommandOutcome Outcome, string? Reason);

/// <param name="RunId">What to undo it by; null when no field changed, and for an undo itself.</param>
public sealed record WorkItemCommandRunResult(int Applied, int Skipped, IReadOnlyList<WorkItemCommandItemResult> Items, Guid? RunId = null);

/// <summary>
/// Runs commands on one item or many. Each edit is made as the caller, with their access, rules and lifecycle, and
/// only by holders of the command's roles when it names any. A command the caller's roles don't include is reported
/// as missing.
/// </summary>
public sealed partial class WorkItemCommandRunner(
    ServiceDeskDbContext db, WorkItemService items, ITypeCatalog catalog, ICurrentCaller currentCaller, ISystemSettings settings, TimeProvider timeProvider,
    ILogger<WorkItemCommandRunner> logger)
{
    public async Task<WorkItemResult<VersionedWorkItem>> RunAsync(Guid id, string key, RunWorkItemCommandRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await FindAsync(key, cancellationToken) is not { } found)
        {
            return Missing(key);
        }

        var result = await items.RunCommandAsync(id, found.Command, found.TypeKeys, request.Note, ifMatch, cancellationToken);
        LogRun(logger, key, result.Error is null ? 1 : 0, result.Error is null ? 0 : 1);
        return result;
    }

    public async Task<WorkItemResult<WorkItemCommandPreview>> PreviewAsync(string key, PreviewWorkItemCommandRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await FindAsync(key, cancellationToken) is not { } found)
        {
            return Missing(key);
        }

        return await PreviewAsync(found.TypeKeys, request, cancellationToken);
    }

    /// <summary>What a bulk update of this type could change among the chosen items, without changing anything.</summary>
    public async Task<WorkItemResult<WorkItemCommandPreview>> PreviewBulkUpdateAsync(PreviewWorkItemBulkUpdateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var typeKeys = await TypeKeysAsync(request.TypeKey, cancellationToken);
        return typeKeys.Count == 0
            ? UnknownType()
            : await PreviewAsync(typeKeys, new PreviewWorkItemCommandRequest(request.WorkItemIds, request.Filter, request.Q), cancellationToken);
    }

    /// <summary>Sets the same fields on many items: a command nobody saved, so everything that holds for commands holds here.</summary>
    public async Task<WorkItemResult<WorkItemCommandRunResult>> BulkUpdateAsync(WorkItemBulkUpdateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var typeKeys = await TypeKeysAsync(request.TypeKey, cancellationToken);
        if (typeKeys.Count == 0)
        {
            return UnknownType();
        }

        var patch = request.Patch ?? [];
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (patch.Count == 0 && note is null)
        {
            return WorkItemError.Invalid("patch", "Set at least one field, or write a note.");
        }

        if (WorkItemCommandService.CheckPatch(patch, WorkItemCommandService.BulkUpdateFields, "A bulk update", WorkItemCommandService.BulkUpdatePatchMaxLength) is { } problem)
        {
            return WorkItemError.Invalid("patch", problem);
        }

        if (!Enum.IsDefined(request.NoteVisibility))
        {
            return WorkItemError.Invalid("noteVisibility", "Choose Public (the requester sees it) or Internal.");
        }

        if (await CheckIdsAsync(request.WorkItemIds, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var update = new WorkItemCommand(Guid.Empty, "bulk_update", request.TypeKey, "Bulk update", patch, order: 0, timeProvider.GetUtcNow());
        update.SetNote(note, request.NoteVisibility);
        var result = await items.RunCommandOnManyAsync(update, typeKeys, [.. request.WorkItemIds.Distinct()], note, cancellationToken);
        if (result.Value is { } run)
        {
            LogBulkUpdate(logger, request.TypeKey, patch.Count, run.Applied, run.Skipped);
        }

        return result;
    }

    private async Task<WorkItemResult<WorkItemCommandPreview>> PreviewAsync(
        IReadOnlyList<string> typeKeys, PreviewWorkItemCommandRequest request, CancellationToken cancellationToken)
    {
        if (request.WorkItemIds is { } ids)
        {
            if (request.Filter is not null || request.Q is not null)
            {
                return WorkItemError.Invalid("workItemIds", "Send either workItemIds, or filter and q.");
            }

            if (await CheckIdsAsync(ids, cancellationToken) is { } invalid)
            {
                return invalid;
            }
        }

        return await items.PreviewCommandAsync(typeKeys, request, cancellationToken);
    }

    public async Task<WorkItemResult<WorkItemCommandRunResult>> RunOnManyAsync(string key, RunWorkItemCommandOnManyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await FindAsync(key, cancellationToken) is not { } found)
        {
            return Missing(key);
        }

        if (await CheckIdsAsync(request.WorkItemIds, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var result = await items.RunCommandOnManyAsync(found.Command, found.TypeKeys, [.. request.WorkItemIds.Distinct()], request.Note, cancellationToken);
        if (result.Value is { } run)
        {
            LogRun(logger, key, run.Applied, run.Skipped);
        }

        return result;
    }

    private async Task<WorkItemError?> CheckIdsAsync(IReadOnlyList<Guid>? ids, CancellationToken cancellationToken)
    {
        var max = await settings.GetAsync(ServiceDeskSettings.MaxCommandItems, cancellationToken);
        return ids is null || ids.Count == 0 || ids.Count > max ? WorkItemError.Invalid("workItemIds", $"Choose between 1 and {max} work items.") : null;
    }

    private static WorkItemError Missing(string key) => WorkItemError.Missing($"Command '{key}' does not exist, or your roles don't include it.");

    /// <summary>An active command the caller may run, with the types it's for.</summary>
    private async Task<(WorkItemCommand Command, IReadOnlyList<string> TypeKeys)?> FindAsync(string key, CancellationToken cancellationToken)
    {
        var command = await db.WorkItemCommands.AsNoTracking().SingleOrDefaultAsync(c => c.Key == key && c.IsActive, cancellationToken);
        var caller = await currentCaller.GetAsync(cancellationToken);
        if (command is null || !command.IsFor(caller.Permissions.RoleKeys))
        {
            return null;
        }

        return (command, await TypeKeysAsync(command.TypeKey, cancellationToken));
    }

    private static WorkItemError UnknownType() => WorkItemError.Invalid("typeKey", "Choose a work item type (GET /api/v1/types).");

    /// <summary>The type and those derived from it; empty when there's no such work item type.</summary>
    private async Task<IReadOnlyList<string>> TypeKeysAsync(string? typeKey, CancellationToken cancellationToken) =>
        typeKey is null
            ? []
            : [.. (await catalog.ListTypesAsync(cancellationToken)).Where(t => t.Family == BaseFamily.WorkItem && t.Lineage.Contains(typeKey)).Select(t => t.Key)];

    [LoggerMessage(EventId = 4310, Level = LogLevel.Information, Message = "Ran command {Key}: {Applied} applied, {Skipped} skipped")]
    private static partial void LogRun(ILogger logger, string key, int applied, int skipped);

    [LoggerMessage(EventId = 4311, Level = LogLevel.Information, Message = "Bulk update of {TypeKey} work items set {FieldCount} fields: {Applied} applied, {Skipped} skipped")]
    private static partial void LogBulkUpdate(ILogger logger, string typeKey, int fieldCount, int applied, int skipped);
}
