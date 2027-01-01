using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Persistence;
using Noetrum.Persistence.BulkRuns;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>
/// Running commands on one item or many. Each edit is made as the caller, like any other, and only by holders of the
/// command's roles when it names any. A command the caller's roles don't include is reported as missing.
/// </summary>
public sealed partial class CmdbService
{
    public async Task<CmdbResult<VersionedConfigurationItem>> RunCommandAsync(Guid id, string key, string? ifMatch, CancellationToken cancellationToken)
    {
        if (await FindCommandAsync(key, cancellationToken) is not { } command)
        {
            return MissingCommand(key);
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return CmdbError.PreconditionRequired;
        }

        var item = await db.Items.Include(i => i.Sources).SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        var result = item is null ? CmdbError.NotFound : await ApplyCommandAsync(item, command, ifMatch, runId: null, cancellationToken);
        LogCommandRun(logger, key, result.Error is null ? 1 : 0, result.Error is null ? 0 : 1);
        return result;
    }

    /// <summary>What the command could be run on among the chosen items, without changing anything.</summary>
    public async Task<CmdbResult<CiCommandPreview>> PreviewCommandAsync(string key, PreviewCiCommandRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await FindCommandAsync(key, cancellationToken) is not { } command)
        {
            return MissingCommand(key);
        }

        return await PreviewAsync(command.TypeKeys, request, cancellationToken);
    }

    /// <summary>What a bulk update of this type could change among the chosen items, without changing anything.</summary>
    public async Task<CmdbResult<CiCommandPreview>> PreviewBulkUpdateAsync(PreviewCiBulkUpdateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var types = await CommandTypeKeysAsync(request.TypeKey, cancellationToken);
        return types.Count == 0 ? UnknownCommandType() : await PreviewAsync(types, request.Target ?? new PreviewCiCommandRequest(), cancellationToken);
    }

    /// <summary>Sets the same fields on many items: a command nobody saved, so everything that holds for commands holds here.</summary>
    public async Task<CmdbResult<CiCommandRunResult>> BulkUpdateAsync(CiBulkUpdateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var types = await CommandTypeKeysAsync(request.TypeKey, cancellationToken);
        if (types.Count == 0)
        {
            return UnknownCommandType();
        }

        if (request.Patch is not { Count: > 0 })
        {
            return CmdbError.Invalid("patch", "Set at least one field.");
        }

        var (patch, problem) = CiCommandPatch.Read(request.Patch, withText: true);
        return patch is null
            ? CmdbError.Invalid("patch", problem!)
            : await RunOnManyAsync("bulk_update", new RunnableCommand("Bulk update", patch, types), request.ItemIds, cancellationToken);
    }

    private async Task<CmdbResult<CiCommandPreview>> PreviewAsync(List<string> types, PreviewCiCommandRequest request, CancellationToken cancellationToken)
    {
        var max = await settings.GetAsync(CmdbSettings.MaxCommandItems, cancellationToken);
        IQueryable<ConfigurationItem>? chosen;
        var ids = request.ItemIds?.Distinct().ToList();
        if (ids is null)
        {
            (chosen, _, var invalid) = await QueryAsync(
                new ConfigurationItemQuery(request.Type, request.Status, request.Q, null, null, request.SeenBefore, request.Expiring, request.Filter), cancellationToken);
            if (chosen is null)
            {
                return invalid!;
            }
        }
        else if (request.HasConditions)
        {
            return CmdbError.Invalid("itemIds", "Send either itemIds, or the list's conditions.");
        }
        else if (CheckCommandItems(request.ItemIds, max) is { } invalid)
        {
            return invalid;
        }
        else
        {
            chosen = db.Items.AsNoTracking().Where(i => ids.Contains(i.Id));
        }

        var ofType = chosen.Where(i => types.Contains(i.TypeKey));
        var caller = await currentCaller.GetAsync(cancellationToken);
        var (isIntegration, clientId) = (caller.IsServicePrincipal, caller.ClientId);
        var targets = await ofType
            .Where(i => !isIntegration || i.ExternalSource == null || i.Sources.Any(s => s.Source == clientId))
            .OrderByDescending(i => i.Id)
            .Select(i => new CiCommandTarget(i.Id, i.Name, i.TypeKey, i.ExternalSource != null))
            .Take(max + 1)
            .ToListAsync(cancellationToken);
        if (targets.Count > max)
        {
            return CmdbError.Invalid("filter", $"This would change more than {max} configuration items. Narrow the search, or choose some of them.");
        }

        var found = await chosen.CountAsync(cancellationToken);
        var otherType = found - await ofType.CountAsync(cancellationToken);
        var total = ids?.Count ?? found;
        return new CiCommandPreview(total, targets, otherType, Math.Max(0, total - otherType - targets.Count));
    }

    /// <summary>
    /// Runs the command on each item by itself, so one that's refused doesn't hold back the others. An item is changed
    /// as it is now: nobody reviewed each one, so there's no earlier version to compare with.
    /// </summary>
    public async Task<CmdbResult<CiCommandRunResult>> RunCommandOnManyAsync(string key, RunCiCommandRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await FindCommandAsync(key, cancellationToken) is not { } command)
        {
            return MissingCommand(key);
        }

        return await RunOnManyAsync(key, command, request.ItemIds, cancellationToken);
    }

    private async Task<CmdbResult<CiCommandRunResult>> RunOnManyAsync(string key, RunnableCommand command, IReadOnlyList<Guid> itemIds, CancellationToken cancellationToken)
    {
        if (CheckCommandItems(itemIds, await settings.GetAsync(CmdbSettings.MaxCommandItems, cancellationToken)) is { } invalid)
        {
            return invalid;
        }

        var me = (await currentPerson.GetAsync(cancellationToken))?.Id;
        var undoable = await BulkRunStore.StartAsync(db, command.Name, me, timeProvider.GetUtcNow(), cancellationToken);
        var results = new List<CiCommandItemResult>(itemIds.Count);
        foreach (var id in itemIds.Distinct())
        {
            // Nothing of the last item may be saved with this one.
            db.ChangeTracker.Clear();
            string? name = null;
            CmdbError? error;
            try
            {
                var item = await db.Items.Include(i => i.Sources).SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
                name = item?.Name;
                error = item is null ? CmdbError.NotFound : (await ApplyCommandAsync(item, command, ifMatch: null, undoable.Id, cancellationToken)).Error;
            }
            catch (Exception ex) when (DatabaseErrors.IsFailure(ex))
            {
                // Earlier items are already saved, so report this one rather than hiding which ones changed.
                LogCommandItemFailed(logger, key, id, ex);
                error = CmdbError.Conflict("It couldn't be saved; try again.");
            }

            results.Add(ItemResult(id, name, error));
        }

        db.ChangeTracker.Clear();
        var result = RunResult(results, await BulkRunStore.FinishAsync(db, undoable.Id, cancellationToken));
        LogCommandRun(logger, key, result.Applied, result.Skipped);
        return result;
    }

    private static CiCommandItemResult ItemResult(Guid id, string? name, CmdbError? error) =>
        new(id, name, error is null ? CiCommandOutcome.Applied : CiCommandOutcome.Skipped, error is null ? null : string.Join(" ", error.Errors.Values.SelectMany(m => m)));

    private static CiCommandRunResult RunResult(List<CiCommandItemResult> results, Guid? runId)
    {
        var applied = results.Count(r => r.Outcome == CiCommandOutcome.Applied);
        return new CiCommandRunResult(applied, results.Count - applied, results, runId);
    }

    private static CmdbError MissingCommand(string key) =>
        CmdbError.Of(CmdbErrorKind.NotFound, $"Command '{key}' does not exist, or your roles don't include it.");

    private static CmdbError? CheckCommandItems(IReadOnlyList<Guid>? ids, int max) =>
        ids is null || ids.Count == 0 || ids.Count > max ? CmdbError.Invalid("itemIds", $"Choose between 1 and {max} configuration items.") : null;

    private sealed record RunnableCommand(string Name, CiCommandPatch Patch, List<string> TypeKeys);

    /// <summary>An active command the caller may run, with the types it's for.</summary>
    private async Task<RunnableCommand?> FindCommandAsync(string key, CancellationToken cancellationToken)
    {
        var command = await db.Commands.AsNoTracking().SingleOrDefaultAsync(c => c.Key == key && c.IsActive, cancellationToken);
        var caller = await currentCaller.GetAsync(cancellationToken);
        if (command is null || !command.IsFor(caller.Permissions.RoleKeys))
        {
            return null;
        }

        var (patch, problem) = CiCommandPatch.Read(command.Patch);
        if (patch is null)
        {
            // Patches are checked when they're saved, so this one was changed some other way.
            throw new InvalidOperationException($"Command '{key}' has an invalid patch: {problem}");
        }

        return new RunnableCommand(command.Name, patch, await CommandTypeKeysAsync(command.TypeKey, cancellationToken));
    }

    private static CmdbError UnknownCommandType() => CmdbError.Invalid("typeKey", "Choose a configuration item type (GET /api/v1/types).");

    /// <summary>The type and those derived from it; empty when there's no such configuration item type.</summary>
    private async Task<List<string>> CommandTypeKeysAsync(string? typeKey, CancellationToken cancellationToken) =>
        typeKey is null
            ? []
            : [.. (await catalog.ListTypesAsync(cancellationToken)).Where(t => t.Family == BaseFamily.ConfigurationItem && t.Lineage.Contains(typeKey)).Select(t => t.Key)];

    /// <param name="runId">The run to keep the change in, so it can be undone.</param>
    private async Task<CmdbResult<VersionedConfigurationItem>> ApplyCommandAsync(
        ConfigurationItem item, RunnableCommand command, string? ifMatch, Guid? runId, CancellationToken cancellationToken)
    {
        if (!command.TypeKeys.Contains(item.TypeKey))
        {
            return CmdbError.Invalid("typeKey", "This command isn't for this type of configuration item.");
        }

        Action<JsonObject, JsonObject>? saving = runId is { } run ? (previous, current) => KeepForUndo(run, item.Id, previous, current) : null;
        return await CheckOwnerAsync(item, cancellationToken) is { } forbidden
            ? forbidden
            : await ReplaceAsync(item, command.Patch.ApplyTo(item), sent: null, ifMatch, bySync: false, saving, cancellationToken);
    }

    [LoggerMessage(EventId = 12050, Level = LogLevel.Information, Message = "Ran configuration item command {Key}: {Applied} applied, {Skipped} skipped")]
    private static partial void LogCommandRun(ILogger logger, string key, int applied, int skipped);

    [LoggerMessage(EventId = 12051, Level = LogLevel.Warning, Message = "Command {Key} couldn't save configuration item {ItemId}")]
    private static partial void LogCommandItemFailed(ILogger logger, string key, Guid itemId, Exception exception);
}
