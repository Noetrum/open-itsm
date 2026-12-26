using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.SharedKernel.Domain;
using static Noetrum.Modules.Metadata.Application.MetadataChecks;

namespace Noetrum.Modules.Metadata.Application;

/// <summary>
/// Reads and sets per-type lifecycles. A type uses its own lifecycle, else its nearest ancestor's, else the
/// built-in default for its family. Only work item types have lifecycles today.
/// </summary>
public sealed partial class LifecycleService(
    MetadataDbContext db,
    TypeRegistry registry,
    TimeProvider timeProvider,
    ILogger<LifecycleService> logger)
{
    public async Task<MetadataResult<VersionedLifecycle>> GetAsync(string typeKey, CancellationToken cancellationToken)
    {
        var hierarchy = await registry.GetAsync(cancellationToken);
        if (!hierarchy.TryResolve(typeKey, out var resolved))
        {
            return MetadataError.NotFound($"Type '{typeKey}' does not exist.");
        }

        if (resolved.Lifecycle is null)
        {
            return MetadataError.NotFound($"Type '{typeKey}' has no lifecycle.");
        }

        // Only a lifecycle declared on this type can be changed through it, so only that one gets an ETag.
        var declared = await db.Lifecycles.AsNoTracking().SingleOrDefaultAsync(l => l.TypeKey == typeKey, cancellationToken);
        if (declared is null)
        {
            return MetadataResult.Success(new VersionedLifecycle(resolved.Lifecycle.ToDto(), null));
        }

        // Build from the stored row, not the cached hierarchy, so the body and the ETag always match.
        return hierarchy.TryGetList(declared.StatusListKey, out var statuses)
            ? MetadataResult.Success(new VersionedLifecycle(LifecycleSnapshot.From(declared, statuses).ToDto(), declared.Version))
            : MetadataError.Conflict(string.Empty, "The lifecycle changed while it was being read. Try again.");
    }

    /// <summary>Creates the type's own lifecycle, or replaces it (then If-Match is required).</summary>
    public async Task<MetadataResult<VersionedLifecycle>> SetAsync(string typeKey, SetLifecycleRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var hierarchy = await registry.GetAsync(cancellationToken);
        if (Check(typeKey, request, hierarchy) is { } invalid)
        {
            return invalid;
        }

        hierarchy.TryGetList(request.StatusListKey, out var statuses);
        var transitions = request.Transitions ?? new Dictionary<string, IReadOnlyList<string>>();
        var existing = await db.Lifecycles.SingleOrDefaultAsync(l => l.TypeKey == typeKey, cancellationToken);
        var stored = ToJson(transitions);
        if (existing is null)
        {
            // Without a stored lifecycle there is no version to match, so a conditional request can't succeed.
            if (!string.IsNullOrWhiteSpace(ifMatch))
            {
                return MetadataError.PreconditionFailed;
            }

            db.Lifecycles.Add(new LifecycleDefinition(NewId(), typeKey, statuses.Key, request.InitialStatus, stored));
        }
        else
        {
            if (CheckIfMatch(ifMatch, existing.Version) is { } precondition)
            {
                LogLifecycleConflict(logger, typeKey);
                return precondition;
            }

            existing.StatusListKey = statuses.Key;
            existing.InitialStatus = request.InitialStatus;
            existing.Transitions = stored;
        }

        if (await SaveAsync(typeKey, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogLifecycleSet(logger, typeKey, statuses.Key, existing is null);
        LogWarnings(typeKey, await registry.GetAsync(cancellationToken));
        return await GetAsync(typeKey, cancellationToken);
    }

    /// <summary>Validates a lifecycle for a type that has none of its own and builds it, without saving.</summary>
    internal MetadataResult<LifecycleDefinition> PlanNew(string typeKey, SetLifecycleRequest request, TypeHierarchy hierarchy)
    {
        if (Check(typeKey, request, hierarchy) is { } invalid)
        {
            return invalid;
        }

        if (hierarchy.TryGetDeclaredLifecycle(typeKey, out _))
        {
            return MetadataError.Conflict("lifecycle", $"Type '{typeKey}' already has its own lifecycle.");
        }

        hierarchy.TryGetList(request.StatusListKey, out var statuses);
        return MetadataResult.Success(new LifecycleDefinition(NewId(), typeKey, statuses!.Key, request.InitialStatus, ToJson(request.Transitions ?? new Dictionary<string, IReadOnlyList<string>>())));
    }

    /// <summary>Validates a replacement for a tracked lifecycle against <paramref name="hierarchy"/> and applies it, without saving.</summary>
    internal static MetadataError? ApplyUpdate(LifecycleDefinition existing, SetLifecycleRequest request, TypeHierarchy hierarchy)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(request);
        if (Check(existing.TypeKey, request, hierarchy) is { } invalid)
        {
            return invalid;
        }

        hierarchy.TryGetList(request.StatusListKey, out var statuses);
        existing.StatusListKey = statuses!.Key;
        existing.InitialStatus = request.InitialStatus;
        existing.Transitions = ToJson(request.Transitions ?? new Dictionary<string, IReadOnlyList<string>>());
        return null;
    }

    private static MetadataError? Check(string typeKey, SetLifecycleRequest request, TypeHierarchy hierarchy)
    {
        if (!hierarchy.TryResolve(typeKey, out var resolved))
        {
            return MetadataError.NotFound($"Type '{typeKey}' does not exist.");
        }

        if (resolved.Type.Family != BaseFamily.WorkItem)
        {
            return MetadataError.Invalid("typeKey", $"Only work item types have lifecycles; '{typeKey}' is a {resolved.Type.Family} type.");
        }

        if (request.StatusListKey is null || !hierarchy.TryGetList(request.StatusListKey, out var statuses))
        {
            return MetadataError.Invalid("statusListKey", $"Value list '{request.StatusListKey}' does not exist.");
        }

        return Invalid(LifecycleChecks.Validate(statuses, request.InitialStatus, request.Transitions ?? new Dictionary<string, IReadOnlyList<string>>()));
    }

    /// <summary>Deletes the type's own lifecycle; it then inherits its ancestor's or the default again.</summary>
    public async Task<MetadataResult<bool>> DeleteAsync(string typeKey, string? ifMatch, CancellationToken cancellationToken)
    {
        var existing = await db.Lifecycles.SingleOrDefaultAsync(l => l.TypeKey == typeKey, cancellationToken);
        if (existing is null)
        {
            return MetadataError.NotFound($"Type '{typeKey}' has no lifecycle of its own.");
        }

        if (CheckIfMatch(ifMatch, existing.Version) is { } precondition)
        {
            LogLifecycleConflict(logger, typeKey);
            return precondition;
        }

        db.Lifecycles.Remove(existing);
        if (await SaveAsync(typeKey, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogLifecycleDeleted(logger, typeKey);
        return MetadataResult.Success(true);
    }

    private async Task<MetadataError?> SaveAsync(string typeKey, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            LogLifecycleConflict(logger, typeKey);
            return MetadataError.PreconditionFailed;
        }
        catch (DbUpdateException)
        {
            // Two first-time PUTs may race; the unique index lets one win and the other gets a 412.
            if (!await db.Lifecycles.AsNoTracking().AnyAsync(l => l.TypeKey == typeKey, cancellationToken))
            {
                throw;
            }

            LogLifecycleConflict(logger, typeKey);
            return MetadataError.PreconditionFailed;
        }

        registry.Invalidate();
        return null;
    }

    private void LogWarnings(string typeKey, TypeHierarchy hierarchy)
    {
        if (!hierarchy.TryResolve(typeKey, out var resolved))
        {
            return;
        }

        foreach (var warning in TypeWarnings.For(resolved).Where(w => w.Code is TypeWarnings.UnreachableStatus or TypeWarnings.NoFinalStatus))
        {
            LogLifecycleWarning(logger, typeKey, warning.Code);
        }
    }

    private static JsonObject ToJson(IReadOnlyDictionary<string, IReadOnlyList<string>> transitions)
    {
        var json = new JsonObject();
        foreach (var (from, targets) in transitions.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            json[from] = new JsonArray([.. (targets ?? []).Select(t => (JsonNode?)JsonValue.Create(t))]);
        }

        return json;
    }

    private Guid NewId() => OrderedIds.Next(timeProvider.GetUtcNow());

    [LoggerMessage(EventId = 3220, Level = LogLevel.Information, Message = "Set lifecycle of type {TypeKey} using statuses {ListKey} (new: {Created})")]
    private static partial void LogLifecycleSet(ILogger logger, string typeKey, string listKey, bool created);

    [LoggerMessage(EventId = 3221, Level = LogLevel.Information, Message = "Deleted lifecycle of type {TypeKey}; it inherits again")]
    private static partial void LogLifecycleDeleted(ILogger logger, string typeKey);

    [LoggerMessage(EventId = 3222, Level = LogLevel.Information, Message = "Concurrency conflict on lifecycle of type {TypeKey}")]
    private static partial void LogLifecycleConflict(ILogger logger, string typeKey);

    [LoggerMessage(EventId = 3223, Level = LogLevel.Warning, Message = "Lifecycle of type {TypeKey} has configuration warning {Code}")]
    private static partial void LogLifecycleWarning(ILogger logger, string typeKey, string code);
}
