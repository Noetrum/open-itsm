using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Modules.Settings.Contracts;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Create, read and update work items. Endpoint policies check the permission exists; this
/// service enforces its scope on every record (row-level security) and the assignment rules.
/// </summary>
public sealed partial class WorkItemService(
    ServiceDeskDbContext db,
    ICurrentCaller currentCaller,
    ICurrentPerson currentPerson,
    IDirectory directory,
    ITypeSchemaService schemas,
    ApprovalStarter approvals,
    TeamAssigner teamAssigner,
    IValueListReader valueLists,
    ISearchFieldCatalog searchFields,
    ISystemSettings settings,
    IAttachmentStore attachmentStore,
    IOptionsMonitor<AttachmentOptions> attachmentOptions,
    TimeProvider timeProvider,
    ILogger<WorkItemService> logger)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 100;

    private static readonly string[] PatchableFields =
        ["title", "description", "priority", "status", "assignmentGroupId", "assigneeId", "ext", .. ItilFields.Paths.Order(StringComparer.Ordinal)];
    private static readonly string[] ReadOnlyFields =
        ["id", "number", "typeKey", "coreTypeKey", "stateCategory", "requester", "requesterId", "createdBy", "createdById", "assignmentGroup", "assignee", "createdAt", "updatedAt", "resolvedAt", "closedAt"];

    public Task<WorkItemResult<VersionedWorkItem>> CreateAsync(CreateWorkItemRequest request, CancellationToken cancellationToken) =>
        CreateAsync(request, externalRef: null, cancellationToken);

    private Task<WorkItemResult<VersionedWorkItem>> CreateAsync(CreateWorkItemRequest request, NewExternalRef? externalRef, CancellationToken cancellationToken) =>
        CreateAsCallerAsync(request, externalRef, checkOnly: false, cancellationToken);

    /// <summary>Whether the caller could create this item now: what would be wrong, or null. Nothing is saved.</summary>
    internal async Task<WorkItemError?> CheckNewAsync(CreateWorkItemRequest request, CancellationToken cancellationToken) =>
        (await CreateAsCallerAsync(request, externalRef: null, checkOnly: true, cancellationToken)).Error;

    private async Task<WorkItemResult<VersionedWorkItem>> CreateAsCallerAsync(CreateWorkItemRequest request, NewExternalRef? externalRef, bool checkOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = await GetActorAsync(cancellationToken);
        if (actor.PersonId is not { } me)
        {
            return WorkItemError.Forbidden("The caller has no person record.");
        }

        var requester = request.RequesterId ?? me;
        if (requester != me && !actor.Permissions.Has(CorePermissions.WorkItemsCreateOnBehalf))
        {
            LogDenied(logger, "create_on_behalf", null);
            return WorkItemError.Forbidden("Creating a work item for someone else requires workitems.create_on_behalf.");
        }

        var group = request.AssignmentGroupId;
        var assignee = request.AssigneeId;
        if ((group is not null || assignee is not null) && !WorkItemAccess.CanAssign(actor, current: null, group, assignee))
        {
            LogDenied(logger, "assign", null);
            return WorkItemError.Forbidden("You may not assign work items to that group or person.");
        }

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        await ValidateRequesterAsync(requester, me, errors, cancellationToken);
        return await CreateCoreAsync(
            new NewWorkItem(request.TypeKey, request.Title, request.Description, request.Priority, requester, me, group, assignee, request.Ext)
            {
                ExternalRef = externalRef,
                Itil = request.ItilValues(),
                DefaultChannel = (await currentCaller.GetAsync(cancellationToken)).IsServicePrincipal ? "api" : null,
                CheckOnly = checkOnly,
            },
            errors,
            cause: null,
            cancellationToken);
    }

    /// <summary>
    /// Validates and saves a new item. Callers have already checked who may create it, for whom and with which
    /// assignment, and may pass errors they found. Shared by the API and automation.
    /// </summary>
    internal async Task<WorkItemResult<VersionedWorkItem>> CreateCoreAsync(
        NewWorkItem request, Dictionary<string, List<string>> errors, EventCause? cause, CancellationToken cancellationToken)
    {
        var title = ValidateTitle(request.Title, errors);
        ValidateDescription(request.Description, errors);
        var priority = request.Priority ?? WorkItem.DefaultPriority;
        ValidatePriority(priority, errors);
        var group = request.AssignmentGroupId;
        var assignee = request.AssigneeId;
        await ValidateAssignmentAsync(group, assignee, errors, cancellationToken);

        var type = await ResolveTypeAsync(request.TypeKey, errors, cancellationToken);
        var itil = ReadItil(request.Itil, errors);
        if (errors.Count > 0 || type is null)
        {
            return Invalid(errors);
        }

        // Metadata guarantees the initial status is an active, open status; check anyway and fail closed.
        var lifecycle = await schemas.GetLifecycleAsync(type.Key, cancellationToken);
        if (lifecycle?.Find(lifecycle.InitialStatus) is not { IsActive: true } initial)
        {
            LogNoLifecycle(logger, type.Key);
            return WorkItemError.Invalid("typeKey", $"'{type.Name}' has no usable lifecycle; ask an administrator to check its statuses.");
        }

        var now = timeProvider.GetUtcNow();
        var item = WorkItem.Create(OrderedIds.Next(now), type.Key, type.CoreTypeKey, title!, NullIfBlank(request.Description),
            priority, request.RequesterId, request.CreatedById, now, request.Ext?.DeepClone().AsObject(), initial.Key, initial.Category);
        item.Assign(group, assignee);

        // A default channel only where the type has one and the caller didn't say.
        if (request.DefaultChannel is { } channel && !itil.ContainsKey(CoreTypeFields.Channel) && CoreTypeFields.TryGet(type.CoreTypeKey, CoreTypeFields.Channel, out _))
        {
            itil[CoreTypeFields.Channel] = channel;
        }

        ApplyItil(item, itil);

        var prepared = await schemas.PrepareAsync(type.Key, ToRecord(item), previous: null, cancellationToken);
        if (!prepared.IsValid)
        {
            return Invalid(prepared.Errors);
        }

        var ruleErrors = await ApplyRuleResultsAsync(item, prepared, cancellationToken);
        await ValidateRequestedForAsync(item, previous: null, ruleErrors, cancellationToken);
        if (await ApprovalGate.RefusalAsync(db, item, previousStatus: null, materialEdit: false, cancellationToken) is { } unapproved)
        {
            AddError(ruleErrors, "status", unapproved);
        }

        IReadOnlyList<IReadOnlyList<Guid>> approvers = [];
        if (request.Catalog?.Policy is { } policy)
        {
            // The gate finds a request's policy by its saved catalog request, which doesn't exist yet: check here.
            if (ApprovalGate.IsWorkStarted(item.StateCategory))
            {
                AddError(ruleErrors, "status", "Requests of this type start in a status that means work is under way, so they can't wait for approval. Ask an administrator to check the type's lifecycle.");
            }

            (approvers, var cantStart) = await approvals.ResolveAsync(policy, item, request.CreatedById, cancellationToken);
            foreach (var message in cantStart?.Errors.Values.SelectMany(m => m) ?? [])
            {
                AddError(ruleErrors, "approval", message);
            }
        }

        if (ruleErrors.Count > 0)
        {
            return Invalid(ruleErrors);
        }

        if (request.CheckOnly)
        {
            return await VersionedAsync(item, cancellationToken);
        }

        db.WorkItems.Add(item);
        await teamAssigner.AssignAsync(item, cancellationToken);
        item.MarkAssigned(now);
        if (request.Catalog is { } catalog)
        {
            db.CatalogRequests.Add(new CatalogRequest(item.Id, catalog.Item.Id, catalog.Item.Key, catalog.Item.Name, catalog.Policy?.Id, catalog.Answers, now));

            // Saved with the request; the first one's task opens from the outbox, once approved.
            db.FulfilmentSteps.AddRange(catalog.Item.Tasks.Select((t, index) =>
                new FulfilmentStep(OrderedIds.Next(now), item.Id, index + 1, t.Title, t.Description, t.AssignmentGroupId ?? catalog.Item.AssignmentGroupId)));
        }

        request.FulfilmentStep?.Start(item.Id, now);
        request.OnSaving?.Invoke(item.Id);
        if (request.ExternalRef is { } externalRef)
        {
            // Saved with the item, so a concurrent upsert of the same id fails on the unique index instead of duplicating.
            db.ExternalRefs.Add(new ExternalRef(OrderedIds.Next(now), item.Id, externalRef.Source, externalRef.ExternalId, now));
        }

        db.EnqueueEvent(WorkItemEvents.Created, new WorkItemEvents.CreatedPayload(item.Id, item.TypeKey, item.CoreTypeKey, cause, cause is null ? request.CreatedById : null, item.StateCategory.ToString()), now);
        if (request.Catalog?.Policy is { } approvedUnder)
        {
            approvals.Add(approvedUnder, item, approvers, request.CreatedById, comment: null, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        LogCreated(logger, item.Id, item.TypeKey);
        return await VersionedAsync(item, cancellationToken);
    }

    public async Task<WorkItemResult<VersionedWorkItem>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var item = await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken);

        return item is null ? WorkItemError.NotFound : await VersionedAsync(item, cancellationToken);
    }

    /// <summary>Whether the caller may read the item (see <see cref="IWorkItemVisibility"/>).</summary>
    public async Task<bool> CanReadAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        return await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .AnyAsync(w => w.Id == id, cancellationToken);
    }

    /// <summary>
    /// What the caller may do with one item they can read, within each permission's scope, so clients show only the
    /// controls that would work. Only a hint: every action is checked again when it's made.
    /// </summary>
    public async Task<WorkItemResult<WorkItemCapabilities>> GetCapabilitiesAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var item = await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        // Notes are written as a person, so an actor without a person record can't add one.
        var comment = actor.PersonId is not null && WorkItemAccess.Allows(actor, CorePermissions.WorkItemsComment, item);
        return new WorkItemCapabilities(
            WorkItemAccess.Allows(actor, CorePermissions.WorkItemsUpdate, item),
            WorkItemAccess.MayChangeAssignment(actor, item),
            comment,
            comment && WorkItemAccess.Allows(actor, CorePermissions.WorkItemsReadInternal, item),
            actor.PersonId is not null && WorkItemAccess.Allows(actor, CorePermissions.WorkItemsEscalate, item),
            actor.PersonId is not null && WorkItemAccess.Allows(actor, CorePermissions.WorkItemsAttach, item));
    }

    /// <summary>Whether the caller may edit the item (see <see cref="IWorkItemVisibility"/>).</summary>
    public async Task<bool> CanUpdateAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        return await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsUpdate))
            .AnyAsync(w => w.Id == id, cancellationToken);
    }

    /// <summary>Summaries of the given items the caller may read (see <see cref="IWorkItemVisibility"/>).</summary>
    public async Task<IReadOnlyList<WorkItemSummary>> GetReadableAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return [];
        }

        var actor = await GetActorAsync(cancellationToken);
        var wanted = ids.Distinct().ToList();
        var items = await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .Where(w => wanted.Contains(w.Id))
            .OrderByDescending(w => w.Id)
            .Select(w => new { w.Id, w.Number, w.TypeKey, w.CoreTypeKey, w.Title, w.Status, w.StateCategory })
            .ToListAsync(cancellationToken);
        return [.. items.Select(w => new WorkItemSummary(w.Id, WorkItem.FormatNumber(w.CoreTypeKey, w.Number), w.TypeKey, w.Title, w.Status, w.StateCategory.ToString()))];
    }

    public async Task<WorkItemResult<WorkItemPage>> ListAsync(WorkItemQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? DefaultPageSize;
        if (limit is < 1 or > MaxPageSize)
        {
            return WorkItemError.Invalid("limit", $"Limit must be between 1 and {MaxPageSize}.");
        }

        return await ReadPageAsync(query, limit, skip: 0, cancellationToken);
    }

    /// <summary>How many items the list would return over all its pages.</summary>
    internal async Task<WorkItemResult<int>> CountAsync(WorkItemQuery query, CancellationToken cancellationToken)
    {
        var (items, invalid) = await QueryAsync(await GetActorAsync(cancellationToken), query, cancellationToken);
        return items is null ? invalid! : await items.CountAsync(cancellationToken);
    }

    /// <summary>A page of the list, of any size.</summary>
    /// <param name="skip">Items to pass over first.</param>
    internal async Task<WorkItemResult<WorkItemPage>> ReadPageAsync(WorkItemQuery query, int limit, int skip, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var (items, invalid) = await QueryAsync(actor, query, cancellationToken);
        if (items is null)
        {
            return invalid!;
        }

        if (!WorkItemSort.TryParse(query.Sort, out var sort))
        {
            return InvalidSort;
        }

        if (query.Before is { } before)
        {
            if (query.Cursor is not null || sort != WorkItemSort.Default)
            {
                return WorkItemError.Invalid("before", "'before' only pages the default order. Page a sorted list with 'cursor'.");
            }

            // UUIDv7 ids sort by creation time, so the id doubles as a stable keyset cursor.
            items = items.Where(w => w.Id.CompareTo(before) < 0);
        }

        if (query.Cursor is { } cursor)
        {
            items = sort.After(items, cursor);
            if (items is null)
            {
                return WorkItemError.Invalid("cursor", "The cursor isn't from a list with this sort. Start again without it.");
            }
        }

        var ordered = sort.Order(items);
        var page = await (skip > 0 ? ordered.Skip(skip) : ordered)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        var hasMore = page.Count > limit;
        if (hasMore)
        {
            page.RemoveAt(page.Count - 1);
        }

        return new WorkItemPage(await ToDtosAsync(page, cancellationToken), hasMore && sort == WorkItemSort.Default ? page[^1].Id : null, hasMore ? sort.CursorAfter(page[^1]) : null);
    }

    private static WorkItemError InvalidSort => WorkItemError.Invalid("sort", $"Sort by {string.Join(", ", WorkItemSort.Fields)}, with '-' in front for descending.");

    /// <summary>
    /// Every item matching the list filters (not paged), in the list's order, for a CSV export. Refused when more than
    /// <see cref="ServiceDeskSettings.MaxExportRows"/> match, rather than silently cutting the export short.
    /// </summary>
    public async Task<WorkItemResult<IReadOnlyList<WorkItemDto>>> ExportAsync(WorkItemQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var actor = await GetActorAsync(cancellationToken);
        var (items, invalid) = await QueryAsync(actor, query, cancellationToken);
        if (items is null)
        {
            return invalid!;
        }

        if (!WorkItemSort.TryParse(query.Sort, out var sort))
        {
            return InvalidSort;
        }

        var max = await settings.GetAsync(ServiceDeskSettings.MaxExportRows, cancellationToken);
        var rows = await sort.Order(items).Take(max + 1).ToListAsync(cancellationToken);
        if (rows.Count > max)
        {
            return WorkItemError.Invalid("filter", $"More than {max} work items match. Narrow the filter to export them.");
        }

        LogExported(logger, rows.Count);
        return new WorkItemResult<IReadOnlyList<WorkItemDto>>(await ToDtosAsync(rows, cancellationToken), null);
    }

    /// <summary>The caller's readable items narrowed by the list filters, or why the filters are invalid.</summary>
    private async Task<(IQueryable<WorkItem>? Items, WorkItemError? Error)> QueryAsync(Actor actor, WorkItemQuery query, CancellationToken cancellationToken)
    {
        var items = db.WorkItems.AsNoTracking().Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead));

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

        if (!string.IsNullOrWhiteSpace(query.Filter))
        {
            if (!WorkItemFilter.TryParse(query.Filter, timeProvider.GetUtcNow(), out var predicate, out var filterError))
            {
                return (null, WorkItemError.Invalid("filter", filterError!));
            }

            items = items.Where(predicate!);
        }

        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            return await ApplySearchTextAsync(items, actor, search, cancellationToken);
        }

        return (items, null);
    }

    /// <summary>Applies a JSON Merge Patch. <paramref name="ifMatch"/> must carry the ETag from the caller's last read.</summary>
    public async Task<WorkItemResult<VersionedWorkItem>> UpdateAsync(Guid id, JsonObject patch, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(patch);
        var actor = await GetActorAsync(cancellationToken);

        // Items the caller can't read are reported as missing so their existence isn't revealed.
        var item = await db.WorkItems
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        if (!WorkItemAccess.Allows(actor, CorePermissions.WorkItemsUpdate, item))
        {
            LogDenied(logger, "update", id);
            return WorkItemError.Forbidden("You may view this work item but not change it.");
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return WorkItemError.PreconditionRequired;
        }

        if (!EntityTag.TryParse(ifMatch, out var expectedVersion) || expectedVersion != item.Version)
        {
            LogConflict(logger, id);
            return WorkItemError.PreconditionFailed;
        }

        return await UpdateCoreAsync(item, patch, expectedVersion, actor, cause: null, cancellationToken);
    }

    /// <summary>
    /// Applies a merge patch to a tracked item and saves it if <paramref name="expectedVersion"/> is still current.
    /// <paramref name="actor"/> limits assignment changes to the caller's scope; automation passes <c>null</c>
    /// because it acts for the administrator who configured it. Everything else is validated either way.
    /// </summary>
    internal Task<WorkItemResult<VersionedWorkItem>> UpdateCoreAsync(
        WorkItem item, JsonObject patch, ulong expectedVersion, Actor? actor, EventCause? cause, CancellationToken cancellationToken) =>
        UpdateCoreAsync(item, patch, expectedVersion, actor, cause, EditExtras.None, cancellationToken);

    /// <param name="Saving">Called with the item's record before and after the edit, when it's about to be saved.</param>
    /// <param name="AssignAutomatically">Whether a new group's automatic assignment picks someone. Undoing puts back who had it, even if that was nobody.</param>
    private sealed record EditExtras(Action<JsonObject, JsonObject>? Saving = null, bool AssignAutomatically = true)
    {
        public static readonly EditExtras None = new();
    }

    private async Task<WorkItemResult<VersionedWorkItem>> UpdateCoreAsync(
        WorkItem item, JsonObject patch, ulong expectedVersion, Actor? actor, EventCause? cause, EditExtras extras, CancellationToken cancellationToken)
    {
        var id = item.Id;
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var changes = ParsePatch(patch, errors);
        if (errors.Count > 0)
        {
            return Invalid(errors);
        }

        var group = changes.AssignmentGroupId.IsSet ? changes.AssignmentGroupId.Value : item.AssignmentGroupId;
        var assignee = changes.AssigneeId.IsSet ? changes.AssigneeId.Value : item.AssigneeId;
        var assignmentChanged = group != item.AssignmentGroupId || assignee != item.AssigneeId;
        if (assignmentChanged)
        {
            if (actor is not null && !WorkItemAccess.CanAssign(actor, item, group, assignee))
            {
                LogDenied(logger, "assign", id);
                return WorkItemError.Forbidden("You may not assign this work item to that group or person.");
            }

            await ValidateAssignmentAsync(group, assignee, errors, cancellationToken);
            if (errors.Count > 0)
            {
                return Invalid(errors);
            }
        }

        StatusInfo? newStatus = null;
        if (changes.Status is { } status && !string.Equals(status, item.Status, StringComparison.Ordinal))
        {
            var lifecycle = await schemas.GetLifecycleAsync(item.TypeKey, cancellationToken);
            (newStatus, var transitionError) = CheckTransition(lifecycle, item, status);
            if (transitionError is not null)
            {
                return transitionError;
            }
        }

        var previous = ToRecord(item);
        var previousStatus = item.Status;
        var now = timeProvider.GetUtcNow();
        ApplyChanges(item, changes, newStatus, group, assignee, now);
        ApplyItil(item, changes.Itil);

        var entry = db.Entry(item);
        if (!entry.Properties.Any(p => p.IsModified))
        {
            return await VersionedAsync(item, cancellationToken);
        }

        var prepared = await schemas.PrepareAsync(item.TypeKey, ToRecord(item), previous, cancellationToken);
        if (!prepared.IsValid)
        {
            return Invalid(prepared.Errors);
        }

        var ruleErrors = await ApplyRuleResultsAsync(item, prepared, cancellationToken);
        await ValidateRequestedForAsync(item, previous, ruleErrors, cancellationToken);

        // Resolved and Closed items need the type's resolution fields: when moving there, or when one is cleared there.
        // Items resolved before the fields existed stay editable otherwise.
        if (item.StateCategory is StateCategory.Resolved or StateCategory.Closed)
        {
            var statusChanged = item.Status != previousStatus;
            foreach (var missing in ItilFields.MissingToResolve(item).Where(f => statusChanged || previous[f.Path] is not null))
            {
                AddError(ruleErrors, missing.Path, $"{missing.Label} is required to resolve or close this {item.CoreTypeKey.Replace('_', ' ')}.");
            }
        }

        var current = ToRecord(item);
        var materialEdit = ApprovalGate.IsMaterialEdit(item.CoreTypeKey, previous, current);
        if (await ApprovalGate.RefusalAsync(db, item, previousStatus, materialEdit, cancellationToken) is { } unapproved)
        {
            AddError(ruleErrors, "status", unapproved);
        }

        if (ruleErrors.Count > 0)
        {
            return Invalid(ruleErrors);
        }

        if (extras.AssignAutomatically && item.AssignmentGroupId != db.Entry(item).Property(w => w.AssignmentGroupId).OriginalValue)
        {
            await teamAssigner.AssignAsync(item, cancellationToken);
        }

        // Entry() runs change detection again, so the event lists rule-made changes too.
        entry = db.Entry(item);
        var modified = entry.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).ToList();
        item.Touch(now);
        if (entry.Property(w => w.AssigneeId).IsModified)
        {
            item.MarkAssigned(now);
        }

        db.EnqueueEvent(WorkItemEvents.Updated,
            new WorkItemEvents.UpdatedPayload(item.Id, item.TypeKey, [.. modified.Select(JsonNamingPolicy.CamelCase.ConvertName)], cause, actor?.PersonId), now);
        if (item.Status != previousStatus)
        {
            db.EnqueueEvent(WorkItemEvents.StateChanged,
                new WorkItemEvents.StateChangedPayload(item.Id, previousStatus, item.Status, item.StateCategory.ToString(), cause, item.TypeKey, actor?.PersonId), now);
        }

        // The UPDATE carries "WHERE xmin = <If-Match>", so a write that lands between our read and
        // this save is detected by the database rather than silently overwritten.
        if (materialEdit && await ApprovalGate.SupersedeAsync(db, item, actor?.PersonId, now, cancellationToken) > 0)
        {
            LogApprovalSuperseded(logger, id);
        }
        else if (item.StateCategory == StateCategory.Closed && item.Status != previousStatus)
        {
            await ApprovalGate.CancelPendingAsync(db, item, actor?.PersonId, now, cancellationToken);
        }

        extras.Saving?.Invoke(previous, ToRecord(item));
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
        return await VersionedAsync(item, cancellationToken);
    }

    internal async Task<Actor> GetActorAsync(CancellationToken cancellationToken)
    {
        var caller = await currentCaller.GetAsync(cancellationToken);
        var person = await currentPerson.GetAsync(cancellationToken);
        return person is null
            ? Actor.Nobody with { Permissions = caller.Permissions }
            : new Actor(person.Id, person.GroupIds, caller.Permissions);
    }

    private async Task<VersionedWorkItem> VersionedAsync(WorkItem item, CancellationToken cancellationToken)
    {
        var dto = (await ToDtosAsync([item], cancellationToken))[0];
        if (item.CoreTypeKey == ApprovalGate.ServiceRequest
            && await db.CatalogRequests.AsNoTracking().SingleOrDefaultAsync(r => r.WorkItemId == item.Id, cancellationToken) is { } request)
        {
            dto = dto with { CatalogRequest = CatalogRequestDto.From(request) };
        }

        return new VersionedWorkItem(dto, item.Version);
    }

    /// <summary>Maps items to DTOs, resolving people and groups to display names in two batched lookups.</summary>
    private async Task<IReadOnlyList<WorkItemDto>> ToDtosAsync(IReadOnlyList<WorkItem> items, CancellationToken cancellationToken)
    {
        var personIds = items.SelectMany(w => new[] { w.RequesterId, w.CreatedById, w.AssigneeId ?? Guid.Empty, w.RequestedForId ?? Guid.Empty }).Where(id => id != Guid.Empty).ToHashSet();
        var groupIds = items.Where(w => w.AssignmentGroupId is not null).Select(w => w.AssignmentGroupId!.Value).ToHashSet();
        var people = await directory.GetPeopleAsync(personIds, cancellationToken);
        var groups = await directory.GetGroupsAsync(groupIds, cancellationToken);

        var lifecycles = new Dictionary<string, LifecycleInfo?>(StringComparer.Ordinal);
        foreach (var typeKey in items.Select(w => w.TypeKey).Distinct(StringComparer.Ordinal))
        {
            lifecycles[typeKey] = await schemas.GetLifecycleAsync(typeKey, cancellationToken);
        }

        // A status the lifecycle no longer has is shown by its key.
        string StatusLabel(WorkItem w) => lifecycles[w.TypeKey]?.Find(w.Status)?.Label ?? w.Status;
        PersonRefDto Person(Guid id) => new(id, people.TryGetValue(id, out var p) ? p.DisplayName : "Unknown person");
        GroupRefDto? Group(Guid? id) => id is not { } g ? null : groups.TryGetValue(g, out var info) ? new(g, info.Key, info.Name) : new(g, "unknown", "Unknown group");

        return [.. items.Select(w => new WorkItemDto(
            w.Id, WorkItem.FormatNumber(w.CoreTypeKey, w.Number), w.TypeKey, w.CoreTypeKey, w.Title, w.Description,
            w.Status, StatusLabel(w), w.StateCategory, w.Priority, Person(w.RequesterId), Person(w.CreatedById), Group(w.AssignmentGroupId),
            w.AssigneeId is { } a ? Person(a) : null, w.CreatedAt, w.UpdatedAt, w.ResolvedAt, w.ClosedAt, (JsonObject)w.Ext.DeepClone(),
            new WorkItemItilDto(w.Category, w.Subcategory, w.Channel, w.Severity, w.Impact, w.Urgency, w.MajorIncident, w.ResolutionCode, w.ResolutionNotes,
                w.RequestedForId is { } f ? Person(f) : null, w.DueAt, w.RootCause, w.Workaround, w.KnownError, w.ChangeType, w.Risk,
                w.PlannedStartAt, w.PlannedEndAt, w.ImplementationPlan, w.BackoutPlan, w.TestPlan, w.BusinessJustification)))];
    }

    internal async Task ValidateRequesterAsync(Guid requester, Guid me, Dictionary<string, List<string>> errors, CancellationToken cancellationToken)
    {
        if (requester == me)
        {
            return;
        }

        var people = await directory.GetPeopleAsync([requester], cancellationToken);
        if (!people.TryGetValue(requester, out var person) || !person.IsActive)
        {
            AddError(errors, "requesterId", "Requester must be an active person.");
        }
    }

    /// <summary>An assignee needs a group and must belong to it; both must exist.</summary>
    private async Task ValidateAssignmentAsync(Guid? group, Guid? assignee, Dictionary<string, List<string>> errors, CancellationToken cancellationToken)
    {
        if (group is { } groupId && !(await directory.GetGroupsAsync([groupId], cancellationToken)).ContainsKey(groupId))
        {
            AddError(errors, "assignmentGroupId", "Assignment group doesn't exist.");
            return;
        }

        if (assignee is not { } assigneeId)
        {
            return;
        }

        var people = await directory.GetPeopleAsync([assigneeId], cancellationToken);
        if (!people.TryGetValue(assigneeId, out var person) || !person.IsActive || person.Kind != PersonKind.Person)
        {
            AddError(errors, "assigneeId", "Assignee must be an active person.");
        }
        else if (group is not { } assignedGroup)
        {
            AddError(errors, "assigneeId", "Set an assignment group when assigning a person.");
        }
        else if (!await directory.IsMemberAsync(assignedGroup, assigneeId, cancellationToken))
        {
            AddError(errors, "assigneeId", "Assignee must be a member of the assignment group.");
        }
    }

    /// <summary>
    /// Copies rule-made changes from the prepared record onto the item. Core values a rule produced are
    /// validated exactly as if a caller had sent them, except that rules act for the administrator who
    /// configured them, so a rule-made assignment isn't limited by the caller's assignment scope.
    /// </summary>
    private async Task<Dictionary<string, List<string>>> ApplyRuleResultsAsync(WorkItem item, PreparedRecord prepared, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (prepared.AppliedRules.Count == 0)
        {
            return errors;
        }

        var setBy = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var applied in prepared.AppliedRules)
        {
            setBy[applied.Path] = applied.RuleKey;
        }

        var record = prepared.Record;
        var group = item.AssignmentGroupId;
        var assignee = item.AssigneeId;
        foreach (var (path, ruleKey) in setBy)
        {
            var ruleErrors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            switch (path)
            {
                case var extPath when extPath.StartsWith("ext.", StringComparison.Ordinal):
                    break;
                case var itilPath when ItilFields.IsItilPath(itilPath):
                    // The prepared record passed Metadata's validation; the values are written below.
                    break;
                case "title":
                    if (ValidateTitle(ReadString(path, record[path], ruleErrors, allowNull: false), ruleErrors) is { } title && ruleErrors.Count == 0)
                    {
                        item.SetTitle(title);
                    }

                    break;
                case "description":
                    var description = ReadString(path, record[path], ruleErrors, allowNull: true);
                    ValidateDescription(description, ruleErrors);
                    if (ruleErrors.Count == 0)
                    {
                        item.SetDescription(NullIfBlank(description));
                    }

                    break;
                case "priority":
                    if (record[path] is JsonValue number && number.GetValueKind() == JsonValueKind.Number && number.TryGetValue<int>(out var priority))
                    {
                        ValidatePriority(priority, ruleErrors);
                        if (ruleErrors.Count == 0)
                        {
                            item.SetPriority(priority);
                        }
                    }
                    else
                    {
                        AddError(ruleErrors, path, "Priority must be a whole number.");
                    }

                    break;
                case "assignmentGroupId":
                    group = ReadId(path, record[path], ruleErrors);
                    break;
                case "assigneeId":
                    assignee = ReadId(path, record[path], ruleErrors);
                    break;
                default:
                    // Metadata allowed a path this module doesn't know how to store; refuse rather than drop it.
                    AddError(ruleErrors, path, $"Rules can't set '{path}' on work items.");
                    break;
            }

            foreach (var (field, messages) in ruleErrors)
            {
                foreach (var message in messages)
                {
                    AddError(errors, field, $"{message} (set by rule '{ruleKey}')");
                }
            }

            db.AttributeToRule(item, path, ruleKey);
        }

        if (group != item.AssignmentGroupId || assignee != item.AssigneeId)
        {
            var assignmentErrors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            await ValidateAssignmentAsync(group, assignee, assignmentErrors, cancellationToken);
            foreach (var (field, messages) in assignmentErrors)
            {
                var source = setBy.GetValueOrDefault(field) ?? setBy.GetValueOrDefault("assignmentGroupId") ?? setBy.GetValueOrDefault("assigneeId");
                foreach (var message in messages)
                {
                    AddError(errors, field, $"{message} (set by rule '{source}')");
                }
            }

            if (assignmentErrors.Count == 0)
            {
                item.Assign(group, assignee);
            }
        }

        if (setBy.Keys.Any(ItilFields.IsItilPath))
        {
            ItilFields.ApplyFrom(record, item);
        }

        var ext = record["ext"] as JsonObject ?? [];
        if (!JsonNode.DeepEquals(ext, item.Ext))
        {
            item.SetExt((JsonObject)ext.DeepClone());
        }

        if (errors.Count > 0)
        {
            LogRuleResultRejected(logger, item.Id, [.. errors.Keys]);
        }

        return errors;
    }

    /// <summary>The record shape rule conditions see: core fields at the root, admin fields under <c>ext</c>.</summary>
    internal static JsonObject ToRecord(WorkItem w)
    {
        var record = Core(w);
        ItilFields.AddTo(record, w);
        return record;
    }

    private static JsonObject Core(WorkItem w) => new()
    {
        ["typeKey"] = w.TypeKey,
        ["title"] = w.Title,
        ["description"] = w.Description,
        ["status"] = w.Status,
        ["stateCategory"] = w.StateCategory.ToString(),
        ["priority"] = w.Priority,
        ["requesterId"] = w.RequesterId.ToString(),
        ["assignmentGroupId"] = w.AssignmentGroupId?.ToString(),
        ["assigneeId"] = w.AssigneeId?.ToString(),
        ["ext"] = w.Ext.DeepClone(),
    };

    /// <summary>Checks a status change against the type's lifecycle and returns the target status when it is allowed.</summary>
    private (StatusInfo? Target, WorkItemError? Error) CheckTransition(LifecycleInfo? lifecycle, WorkItem item, string status)
    {
        if (lifecycle is null)
        {
            LogNoLifecycle(logger, item.TypeKey);
            return (null, WorkItemError.Invalid("status", "This work item's type has no lifecycle, so its status can't change."));
        }

        var target = lifecycle.Find(status);
        if (target is null || !target.IsActive)
        {
            var valid = lifecycle.Statuses.Where(s => s.IsActive).Select(s => s.Key);
            return (null, WorkItemError.Invalid("status", target is null
                ? $"Unknown status '{status}'. Valid: {string.Join(", ", valid)}."
                : $"Status '{status}' is no longer in use. Valid: {string.Join(", ", valid)}."));
        }

        if (lifecycle.Find(item.Status) is null)
        {
            // The type's lifecycle moved to a different status list; let the item move anywhere active so it can be repaired.
            LogStatusRepair(logger, item.Id, item.Status, status);
            return (target, null);
        }

        if (lifecycle.CanTransition(item.Status, status))
        {
            return (target, null);
        }

        var allowed = lifecycle.NextStatuses(item.Status).Where(s => lifecycle.Find(s) is { IsActive: true }).ToList();
        return (null, WorkItemError.Invalid("status", allowed.Count == 0
            ? $"'{item.Status}' is final; the work item can't change status."
            : $"Can't move from '{item.Status}' to '{status}'. Allowed: {string.Join(", ", allowed)}."));
    }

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

    private static void ApplyChanges(WorkItem item, PatchChanges changes, StatusInfo? newStatus, Guid? group, Guid? assignee, DateTimeOffset now)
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

        if (newStatus is not null)
        {
            item.SetStatus(newStatus.Key, newStatus.Category, now);
        }

        if (group != item.AssignmentGroupId || assignee != item.AssigneeId)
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
                case "assignmentGroupId":
                case "assigneeId":
                    var reference = ReadId(key, value, errors);
                    changes = key == "assigneeId" ? changes with { AssigneeId = new(reference) } : changes with { AssignmentGroupId = new(reference) };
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
                case var itilPath when ItilFields.IsItilPath(itilPath):
                    if (ItilFields.ShapeError(itilPath, value) is { } shape)
                    {
                        AddError(errors, key, $"'{key}' {shape}.");
                    }
                    else
                    {
                        changes.Itil[itilPath] = value?.DeepClone();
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

    private static Guid? ReadId(string key, JsonNode? value, Dictionary<string, List<string>> errors)
    {
        if (value is null)
        {
            return null;
        }

        if (value is JsonValue v && v.GetValueKind() == JsonValueKind.String && Guid.TryParse(v.GetValue<string>(), out var id) && id != Guid.Empty)
        {
            return id;
        }

        AddError(errors, key, $"'{key}' must be an id or null.");
        return null;
    }

    /// <summary>Shape-checks built-in ITIL values sent on create; Metadata validates them with the record.</summary>
    private static JsonObject ReadItil(JsonObject? values, Dictionary<string, List<string>> errors)
    {
        var itil = new JsonObject();
        foreach (var (path, value) in values ?? [])
        {
            if (ItilFields.ShapeError(path, value) is { } shape)
            {
                AddError(errors, path, $"'{path}' {shape}.");
            }
            else if (value is not null)
            {
                itil[path] = value.DeepClone();
            }
        }

        return itil;
    }

    /// <summary>Overlays shape-checked ITIL values (a merge: null clears) on the item's current ones.</summary>
    private static void ApplyItil(WorkItem item, JsonObject values)
    {
        if (values.Count == 0)
        {
            return;
        }

        var record = new JsonObject();
        ItilFields.AddTo(record, item);
        foreach (var (path, value) in values)
        {
            record[path] = value?.DeepClone();
        }

        ItilFields.ApplyFrom(record, item);
    }

    /// <summary>The requested-for person, when newly set, must be an active person: they'll be able to see the item.</summary>
    private async Task ValidateRequestedForAsync(WorkItem item, JsonObject? previous, Dictionary<string, List<string>> errors, CancellationToken cancellationToken)
    {
        if (item.RequestedForId is not { } person || previous?[CoreTypeFields.RequestedForId]?.GetValue<string>() == person.ToString())
        {
            return;
        }

        var people = await directory.GetPeopleAsync([person], cancellationToken);
        if (!people.TryGetValue(person, out var found) || !found.IsActive)
        {
            AddError(errors, CoreTypeFields.RequestedForId, "Requested for must be an active person.");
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

    /// <summary>A work item to create, after the caller's permission checks.</summary>
    internal sealed record NewWorkItem(
        string? TypeKey, string? Title, string? Description, int? Priority, Guid RequesterId, Guid CreatedById, Guid? AssignmentGroupId, Guid? AssigneeId, JsonObject? Ext)
    {
        public NewExternalRef? ExternalRef { get; init; }

        /// <summary>Built-in ITIL field values by path, unchecked.</summary>
        public JsonObject? Itil { get; init; }

        /// <summary>The channel to record when the type has one and the request didn't set it.</summary>
        public string? DefaultChannel { get; init; }

        /// <summary>The tracked fulfilment step this task is for, saved with it.</summary>
        public FulfilmentStep? FulfilmentStep { get; init; }

        /// <summary>Changes something else tracked by this context in the same save, once the item is known to be valid.</summary>
        public Action<Guid>? OnSaving { get; init; }

        /// <summary>Stops before saving, to find out whether it could be created.</summary>
        public bool CheckOnly { get; init; }

        /// <summary>The catalog item being requested, with its answers, when it comes from the catalog.</summary>
        public NewCatalogRequest? Catalog { get; init; }
    }

    /// <param name="Policy">The policy whose approval is asked for as the request is created, or null for none.</param>
    internal sealed record NewCatalogRequest(CatalogItem Item, List<CatalogAnswer> Answers, ApprovalPolicy? Policy);

    internal sealed record NewExternalRef(string Source, string ExternalId);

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

        public Optional<Guid?> AssignmentGroupId { get; init; }

        public Optional<Guid?> AssigneeId { get; init; }

        public Optional<JsonObject?>? Ext { get; init; }

        /// <summary>Built-in ITIL fields in the patch, shape-checked; Metadata validates them with the record.</summary>
        public JsonObject Itil { get; } = [];
    }

    [LoggerMessage(EventId = 4000, Level = LogLevel.Information, Message = "Created work item {WorkItemId} of type {TypeKey}")]
    private static partial void LogCreated(ILogger logger, Guid workItemId, string typeKey);

    [LoggerMessage(EventId = 4001, Level = LogLevel.Information, Message = "Updated work item {WorkItemId}: {Fields}")]
    private static partial void LogUpdated(ILogger logger, Guid workItemId, IReadOnlyList<string> fields);

    [LoggerMessage(EventId = 4002, Level = LogLevel.Warning, Message = "Denied {Action} on work item {WorkItemId}")]
    private static partial void LogDenied(ILogger logger, string action, Guid? workItemId);

    [LoggerMessage(EventId = 4003, Level = LogLevel.Information, Message = "Concurrency conflict on work item {WorkItemId}")]
    private static partial void LogConflict(ILogger logger, Guid workItemId);

    [LoggerMessage(EventId = 4007, Level = LogLevel.Information, Message = "Work item {WorkItemId} was edited materially; its approval requests were superseded")]
    private static partial void LogApprovalSuperseded(ILogger logger, Guid workItemId);

    [LoggerMessage(EventId = 4005, Level = LogLevel.Error, Message = "Work item type {TypeKey} has no usable lifecycle")]
    private static partial void LogNoLifecycle(ILogger logger, string typeKey);

    [LoggerMessage(EventId = 4006, Level = LogLevel.Warning, Message = "Work item {WorkItemId} is in status {FromStatus}, which its lifecycle no longer has; allowing a move to {ToStatus}")]
    private static partial void LogStatusRepair(ILogger logger, Guid workItemId, string fromStatus, string toStatus);

    [LoggerMessage(EventId = 4004, Level = LogLevel.Warning, Message = "Rules produced invalid values for work item {WorkItemId}: {Fields}")]
    private static partial void LogRuleResultRejected(ILogger logger, Guid workItemId, IReadOnlyList<string> fields);

    [LoggerMessage(EventId = 4330, Level = LogLevel.Information, Message = "Exported {Count} work items as CSV")]
    private static partial void LogExported(ILogger logger, int count);
}
