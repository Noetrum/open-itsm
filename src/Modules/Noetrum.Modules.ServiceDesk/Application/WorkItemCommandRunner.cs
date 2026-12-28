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

[JsonConverter(typeof(JsonStringEnumConverter<WorkItemCommandOutcome>))]
public enum WorkItemCommandOutcome
{
    Applied,
    Skipped,
}

/// <param name="Number">Null when the caller can't read the item.</param>
/// <param name="Reason">Why a skipped item wasn't changed.</param>
public sealed record WorkItemCommandItemResult(Guid Id, string? Number, WorkItemCommandOutcome Outcome, string? Reason);

public sealed record WorkItemCommandRunResult(int Applied, int Skipped, IReadOnlyList<WorkItemCommandItemResult> Items);

/// <summary>
/// Runs commands on one item or many. Each edit is made as the caller, with their access, rules and lifecycle, and
/// only by holders of the command's roles when it names any. A command the caller's roles don't include is reported
/// as missing.
/// </summary>
public sealed partial class WorkItemCommandRunner(
    ServiceDeskDbContext db, WorkItemService items, ITypeCatalog catalog, ICurrentCaller currentCaller, ISystemSettings settings, ILogger<WorkItemCommandRunner> logger)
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

        return await items.PreviewCommandAsync(found.TypeKeys, request, cancellationToken);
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

        var types = await catalog.ListTypesAsync(cancellationToken);
        return (command, [.. types.Where(t => t.Family == BaseFamily.WorkItem && t.Lineage.Contains(command.TypeKey)).Select(t => t.Key)]);
    }

    [LoggerMessage(EventId = 4310, Level = LogLevel.Information, Message = "Ran command {Key}: {Applied} applied, {Skipped} skipped")]
    private static partial void LogRun(ILogger logger, string key, int applied, int skipped);
}
