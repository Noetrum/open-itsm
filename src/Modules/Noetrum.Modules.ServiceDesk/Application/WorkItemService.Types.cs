using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Concurrency;
using Npgsql;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Type-scoped access (<c>/types/{typeKey}/items</c>) and upsert by external id. Every operation goes through
/// the same checks as <c>/work-items</c>; the type in the path only narrows what is found.
/// </summary>
public sealed partial class WorkItemService
{
    private static readonly WorkItemError TypeNotFound = WorkItemError.Missing("No such work item type.");

    public async Task<WorkItemResult<WorkItemPage>> ListByTypeAsync(string typeKey, WorkItemQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return await FindWorkItemTypeAsync(typeKey, cancellationToken) is null
            ? TypeNotFound
            : await ListAsync(query with { TypeKey = typeKey, CoreType = null }, cancellationToken);
    }

    public async Task<WorkItemResult<VersionedWorkItem>> CreateByTypeAsync(string typeKey, CreateWorkItemRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await FindWorkItemTypeAsync(typeKey, cancellationToken) is null)
        {
            return TypeNotFound;
        }

        return request.TypeKey is { } bodyType && !string.Equals(bodyType, typeKey, StringComparison.Ordinal)
            ? WorkItemError.Invalid("typeKey", $"The body says '{bodyType}' but the path says '{typeKey}'. Leave typeKey out.")
            : await CreateAsync(request with { TypeKey = typeKey }, cancellationToken);
    }

    public async Task<WorkItemResult<VersionedWorkItem>> GetByTypeAsync(string typeKey, Guid id, CancellationToken cancellationToken)
    {
        var result = await GetAsync(id, cancellationToken);
        return result.Value is { } found && !string.Equals(found.Item.TypeKey, typeKey, StringComparison.Ordinal) ? WorkItemError.NotFound : result;
    }

    public async Task<WorkItemResult<VersionedWorkItem>> UpdateByTypeAsync(string typeKey, Guid id, JsonObject patch, string? ifMatch, CancellationToken cancellationToken)
    {
        // An item of another type is "not found" here whether or not the caller could see it, so nothing leaks.
        var storedType = await db.WorkItems.AsNoTracking().Where(w => w.Id == id).Select(w => w.TypeKey).SingleOrDefaultAsync(cancellationToken);
        return string.Equals(storedType, typeKey, StringComparison.Ordinal)
            ? await UpdateAsync(id, patch, ifMatch, cancellationToken)
            : WorkItemError.NotFound;
    }

    /// <summary>The external ids linked to a work item the caller can read.</summary>
    public async Task<WorkItemResult<IReadOnlyList<ExternalRefDto>>> ListExternalRefsAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        if (!await db.WorkItems.AsNoTracking().Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead)).AnyAsync(w => w.Id == id, cancellationToken))
        {
            return WorkItemError.NotFound;
        }

        return await db.ExternalRefs.AsNoTracking()
            .Where(r => r.WorkItemId == id)
            .OrderBy(r => r.Source).ThenBy(r => r.ExternalId)
            .Select(r => new ExternalRefDto(r.Source, r.ExternalId, r.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    /// <summary>The item the calling integration linked to <paramref name="externalId"/>.</summary>
    public async Task<WorkItemResult<VersionedWorkItem>> GetByExternalIdAsync(string typeKey, string externalId, CancellationToken cancellationToken)
    {
        var (source, sourceError) = await ExternalSourceAsync(externalId, cancellationToken);
        if (sourceError is not null || source is null)
        {
            return sourceError ?? WorkItemError.NotFound;
        }

        var workItemId = await db.ExternalRefs.AsNoTracking()
            .Where(r => r.Source == source && r.ExternalId == externalId)
            .Select(r => (Guid?)r.WorkItemId)
            .SingleOrDefaultAsync(cancellationToken);
        return workItemId is { } id ? await GetByTypeAsync(typeKey, id, cancellationToken) : WorkItemError.NotFound;
    }

    /// <summary>
    /// Creates the item linked to <paramref name="externalId"/> for the calling integration, or updates it with
    /// the body as a merge patch. <c>If-None-Match: *</c> only creates; <c>If-Match</c> only updates that version;
    /// with neither, the update applies to the current version, which suits one-way sync.
    /// </summary>
    public async Task<WorkItemResult<UpsertedWorkItem>> UpsertByExternalIdAsync(
        string typeKey, string externalId, JsonObject body, string? ifMatch, string? ifNoneMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (externalId.StartsWith(AlertExternalIdPrefix, StringComparison.Ordinal))
        {
            // Monitoring alerts keep their dedup keys under this prefix; sync can't create or take over those links.
            return WorkItemError.Invalid("externalId", $"External ids starting with '{AlertExternalIdPrefix}' are reserved for monitoring alerts.");
        }

        var (source, sourceError) = await ExternalSourceAsync(externalId, cancellationToken);
        if (sourceError is not null || source is null)
        {
            return sourceError ?? WorkItemError.Forbidden("Only integrations can link external ids.");
        }

        if (await FindWorkItemTypeAsync(typeKey, cancellationToken) is null)
        {
            return TypeNotFound;
        }

        if (ifNoneMatch is not null && ifNoneMatch.Trim() != "*")
        {
            return WorkItemError.Invalid("If-None-Match", "Only 'If-None-Match: *' (create only) is supported.");
        }

        // A concurrent upsert of the same id can create it first; then this one becomes an update.
        for (var attempt = 0; ; attempt++)
        {
            var linked = await db.ExternalRefs.AsNoTracking()
                .Where(r => r.Source == source && r.ExternalId == externalId)
                .Select(r => (Guid?)r.WorkItemId)
                .SingleOrDefaultAsync(cancellationToken);
            if (linked is { } id)
            {
                return ifNoneMatch is not null
                    ? WorkItemError.PreconditionFailedBecause($"'{externalId}' is already linked to a work item.")
                    : await UpdateLinkedAsync(typeKey, id, body, ifMatch, cancellationToken);
            }

            if (!string.IsNullOrWhiteSpace(ifMatch))
            {
                return WorkItemError.PreconditionFailedBecause($"Nothing is linked to '{externalId}' yet, so If-Match can't match.");
            }

            CreateWorkItemRequest? request;
            try
            {
                request = body.Deserialize<CreateWorkItemRequest>(JsonSerializerOptions.Web);
            }
            catch (JsonException ex)
            {
                return WorkItemError.Invalid(string.IsNullOrEmpty(ex.Path) ? string.Empty : ex.Path.TrimStart('$', '.'), "This value has the wrong type.");
            }

            if (request is null)
            {
                return WorkItemError.Invalid(string.Empty, "Send the work item as a JSON object.");
            }

            if (request.TypeKey is { } bodyType && !string.Equals(bodyType, typeKey, StringComparison.Ordinal))
            {
                return WorkItemError.Invalid("typeKey", $"The body says '{bodyType}' but the path says '{typeKey}'. Leave typeKey out.");
            }

            try
            {
                var created = await CreateAsync(request with { TypeKey = typeKey }, new NewExternalRef(source, externalId), cancellationToken);
                if (created.Value is { } item)
                {
                    LogExternalLinked(logger, item.Item.Id, source, externalId);
                    return new UpsertedWorkItem(item, Created: true);
                }

                return created.Error ?? WorkItemError.NotFound;
            }
            catch (DbUpdateException ex) when (attempt == 0 && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.ChangeTracker.Clear();
                LogExternalRace(logger, source, externalId);
            }
        }
    }

    private async Task<WorkItemResult<UpsertedWorkItem>> UpdateLinkedAsync(string typeKey, Guid id, JsonObject body, string? ifMatch, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var item = await db.WorkItems
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
        if (item is null)
        {
            // The link is the caller's own, so saying it exists reveals nothing new.
            return WorkItemError.Forbidden("This external id is linked to a work item you can no longer see.");
        }

        if (!string.Equals(item.TypeKey, typeKey, StringComparison.Ordinal))
        {
            return WorkItemError.Conflict($"This external id is linked to a work item of type '{item.TypeKey}'.");
        }

        if (!WorkItemAccess.Allows(actor, CorePermissions.WorkItemsUpdate, item))
        {
            LogDenied(logger, "update", id);
            return WorkItemError.Forbidden("You may view this work item but not change it.");
        }

        var version = item.Version;
        if (!string.IsNullOrWhiteSpace(ifMatch) && (!EntityTag.TryParse(ifMatch, out version) || version != item.Version))
        {
            LogConflict(logger, id);
            return WorkItemError.PreconditionFailed;
        }

        // A sync tool sends the whole record every time; fields that can only be set on create may repeat their
        // current value but not change it.
        var patch = body.DeepClone().AsObject();
        if (patch.Remove("typeKey", out var bodyType) && bodyType is not null
            && !(bodyType.GetValueKind() == JsonValueKind.String && bodyType.GetValue<string>() == item.TypeKey))
        {
            return WorkItemError.Invalid("typeKey", "A work item's type can't change.");
        }

        if (patch.Remove("requesterId", out var requester) && requester is not null
            && !(requester.GetValueKind() == JsonValueKind.String && Guid.TryParse(requester.GetValue<string>(), out var requesterId) && requesterId == item.RequesterId))
        {
            return WorkItemError.Invalid("requesterId", "The requester is set when a work item is created and can't change.");
        }

        var updated = await UpdateCoreAsync(item, patch, version, actor, cause: null, cancellationToken);
        return updated.Value is { } value ? new UpsertedWorkItem(value, Created: false) : updated.Error ?? WorkItemError.NotFound;
    }

    /// <summary>The calling integration's namespace for external ids.</summary>
    private async Task<(string? Source, WorkItemError? Error)> ExternalSourceAsync(string externalId, CancellationToken cancellationToken)
    {
        var caller = await currentCaller.GetAsync(cancellationToken);
        if (!caller.IsServicePrincipal || string.IsNullOrEmpty(caller.ClientId) || caller.ClientId.Length > ExternalRef.SourceMaxLength)
        {
            return (null, WorkItemError.Forbidden("External ids belong to integrations: call with an integration client's token or API key."));
        }

        return ExternalRef.IsValidExternalId(externalId)
            ? (caller.ClientId, null)
            : (null, WorkItemError.Invalid("externalId", $"External ids are 1-{ExternalRef.ExternalIdMaxLength} characters, without slashes, control characters or surrounding spaces."));
    }

    private async Task<TypeSchemaInfo?> FindWorkItemTypeAsync(string typeKey, CancellationToken cancellationToken) =>
        await schemas.GetTypeAsync(typeKey, cancellationToken) is { Family: BaseFamily.WorkItem } type ? type : null;

    [LoggerMessage(EventId = 4020, Level = LogLevel.Information, Message = "Created work item {WorkItemId} linked to {ExternalId} in {Source}")]
    private static partial void LogExternalLinked(ILogger logger, Guid workItemId, string source, string externalId);

    [LoggerMessage(EventId = 4021, Level = LogLevel.Information, Message = "Upsert of {ExternalId} in {Source} raced another request; retrying as an update")]
    private static partial void LogExternalRace(ILogger logger, string source, string externalId);
}
