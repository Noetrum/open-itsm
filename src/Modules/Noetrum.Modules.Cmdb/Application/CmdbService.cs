using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Expressions.Queries;
using Noetrum.Modules.Cmdb.Contracts;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.Settings.Contracts;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>
/// Configuration items and their relationships. Endpoints require <c>cmdb.read</c> to read and <c>cmdb.manage</c> to
/// change. Items are typed by Metadata (family ConfigurationItem): extension fields are validated and the type's rules
/// run on every save, as for work items.
/// </summary>
public sealed partial class CmdbService(
    CmdbDbContext db,
    ITypeSchemaService schemas,
    ITypeCatalog catalog,
    ISearchFieldCatalog searchFields,
    IDirectory directory,
    ICurrentCaller currentCaller,
    ICurrentPerson currentPerson,
    ISystemSettings settings,
    IOptionsMonitor<SecurityOptions> security,
    TimeProvider timeProvider,
    ILogger<CmdbService> logger)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
    public const int SearchMaxLength = 200;

    public async Task<CmdbResult<ConfigurationItemPage>> ListAsync(ConfigurationItemQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var take = query.Limit ?? DefaultPageSize;
        if (take is < 1 or > MaxPageSize)
        {
            return CmdbError.Invalid("limit", $"Limit must be between 1 and {MaxPageSize}.");
        }

        var (items, words, invalid) = await QueryAsync(query, cancellationToken);
        if (items is null)
        {
            return invalid!;
        }

        if (words is { Length: > 0 } text)
        {
            var hits = await items
                .OrderByRelevance(db.Database, text, i => i.Name)
                .ThenByDescending(i => i.Id)
                .Take(take)
                .Select(ListRow)
                .ToListAsync(cancellationToken);
            return new ConfigurationItemPage(await ToListItemsAsync(hits, cancellationToken), null);
        }

        if (query.Before is { } before)
        {
            items = items.Where(i => i.Id < before);
        }

        var page = await items.OrderByDescending(i => i.Id).Take(take + 1).Select(ListRow).ToListAsync(cancellationToken);
        return new ConfigurationItemPage(await ToListItemsAsync([.. page.Take(take)], cancellationToken), page.Count > take ? page[take - 1].Item.Id : null);
    }

    /// <summary>The items a list's conditions match, in no order, and the words searched for; <c>Before</c> and <c>Limit</c> are left to the caller.</summary>
    private async Task<(IQueryable<ConfigurationItem>? Items, string? Words, CmdbError? Error)> QueryAsync(ConfigurationItemQuery query, CancellationToken cancellationToken)
    {
        var text = query.Q?.Trim();
        if (text is { Length: > SearchMaxLength } || (text is not null && text.Any(char.IsControl)))
        {
            return (null, null, CmdbError.Invalid("q", $"Search text can be at most {SearchMaxLength} characters, without control characters."));
        }

        var items = db.Items.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Filter))
        {
            if (!JsonLogicFilter.TryParse(query.Filter, timeProvider.GetUtcNow(), ConfigurationItemFilter.Fields, out var predicate, out var filterError))
            {
                return (null, null, CmdbError.Invalid("filter", filterError!));
            }

            items = items.Where(predicate!);
        }

        if (!string.IsNullOrWhiteSpace(query.Type))
        {
            // The type and everything derived from it (servers are computers).
            var types = await catalog.ListTypesAsync(cancellationToken);
            var keys = types.Where(t => t.Family == BaseFamily.ConfigurationItem && t.Lineage.Contains(query.Type, StringComparer.Ordinal)).Select(t => t.Key).ToList();
            items = items.Where(i => keys.Contains(i.TypeKey));
        }

        if (query.Status is { } status)
        {
            items = items.Where(i => i.Status == status);
        }

        if (query.SeenBefore?.ToUniversalTime() is { } seenBefore)
        {
            // Npgsql only writes UTC offsets; a client's local time would otherwise fail the query.
            // Synced items their integration hasn't sent since; items made by people are never stale.
            items = items.Where(i => i.LastSeenAt != null && i.LastSeenAt < seenBefore);
        }

        if (query.Expiring)
        {
            var period = await settings.GetAsync(CmdbSettings.ExpiryReminderDays, cancellationToken);
            var today = LocalDays.DayOf(timeProvider.GetUtcNow(), (await currentCaller.GetAsync(cancellationToken)).TimeZone);
            items = items.Expiring(today, period == 0 ? CiExpiry.DefaultPeriodDays : period);
        }

        if (!string.IsNullOrEmpty(text))
        {
            return await ApplySearchTextAsync(items, text, cancellationToken);
        }

        return (items, null, null);
    }

    public async Task<VersionedConfigurationItem?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Items.AsNoTracking().Include(i => i.Sources).SingleOrDefaultAsync(i => i.Id == id, cancellationToken) is { } item
            ? await ToVersionedAsync(item, cancellationToken)
            : null;

    public Task<CmdbResult<VersionedConfigurationItem>> CreateAsync(CreateConfigurationItemRequest request, CancellationToken cancellationToken) =>
        CreateAsync(request, external: null, cancellationToken);

    private async Task<CmdbResult<VersionedConfigurationItem>> CreateAsync(
        CreateConfigurationItemRequest request, (string Source, string Id)? external, CancellationToken cancellationToken)
    {
        var built = await BuildAsync(request, external, cancellationToken);
        if (built.Value is not { } item)
        {
            return built.Error!;
        }

        Add(item);
        await db.SaveChangesAsync(cancellationToken);
        LogCreated(logger, item.Id, item.TypeKey);
        return await ToVersionedAsync(item, cancellationToken);
    }

    /// <summary>A validated new item with its type's rules applied, not yet added.</summary>
    private async Task<CmdbResult<ConfigurationItem>> BuildAsync(
        CreateConfigurationItemRequest request, (string Source, string Id)? external, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var type = await ResolveTypeAsync(request.TypeKey, errors, cancellationToken);
        var (name, description) = ValidateText(request.Name, request.Description, errors);
        ValidateStatus(request.Status, errors);
        await ValidateGroupAsync(request.OwnerGroupId, errors, cancellationToken);
        if (errors.Count > 0 || type is null)
        {
            return CmdbError.Invalid(errors);
        }

        var now = timeProvider.GetUtcNow();
        var item = new ConfigurationItem(OrderedIds.Next(now), type.Key, type.CoreTypeKey, name!, description, request.Status ?? CiStatus.Active,
            request.OwnerGroupId, request.Ext?.DeepClone().AsObject() ?? [], now);
        if (external is { } link)
        {
            item.LinkExternal(OrderedIds.Next(now), link.Source, link.Id, now);
        }

        // Before the type's rules run: what they fill in belongs to nobody, so any source may replace it.
        var owners = FieldPrecedence.ForNew(item, request.Status is not null, await WriterAsync(cancellationToken));
        if (await PrepareAsync(item, previous: null, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        item.SetFieldSources(FieldPrecedence.Prune(owners, item.Ext));
        return item;
    }

    private void Add(ConfigurationItem item)
    {
        db.Items.Add(item);
        db.EnqueueEvent(CmdbEvents.Created, new CmdbEvents.CreatedPayload(item.Id, item.TypeKey, item.CoreTypeKey, item.Status.ToString(), item.ExternalSource), item.CreatedAt);
    }

    public async Task<CmdbResult<VersionedConfigurationItem>> UpdateAsync(Guid id, UpdateConfigurationItemRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var item = await db.Items.Include(i => i.Sources).SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (item is null)
        {
            return CmdbError.NotFound;
        }

        if (await CheckOwnerAsync(item, cancellationToken) is { } forbidden)
        {
            return forbidden;
        }

        return string.IsNullOrWhiteSpace(ifMatch)
            ? CmdbError.PreconditionRequired
            : await ReplaceAsync(item, request, sent: null, ifMatch, bySync: false, cancellationToken);
    }

    /// <summary>
    /// An integration may only change items it syncs and ones nobody syncs; people may edit any. Which fields of a shared
    /// item it may change is up to <see cref="FieldPrecedence"/>.
    /// </summary>
    private async Task<CmdbError?> CheckOwnerAsync(ConfigurationItem item, CancellationToken cancellationToken) =>
        item.Sources.Count > 0 && await currentCaller.GetAsync(cancellationToken) is { IsServicePrincipal: true } caller && item.SourceOf(caller.ClientId) is null
            ? CmdbError.Forbidden("Another integration syncs this item, so only it can change the item.")
            : null;

    /// <summary>Replaces a tracked item's fields; <paramref name="ifMatch"/>, when given, must be its current ETag.</summary>
    /// <param name="sent">The fields the request names, when it doesn't name all of them (see <see cref="FieldPrecedence"/>).</param>
    /// <param name="bySync">An integration's sync sent it, so it was seen (see <see cref="ConfigurationItem.LastSeenAt"/>).</param>
    private Task<CmdbResult<VersionedConfigurationItem>> ReplaceAsync(
        ConfigurationItem item, UpdateConfigurationItemRequest request, IReadOnlySet<string>? sent, string? ifMatch, bool bySync, CancellationToken cancellationToken) =>
        ReplaceAsync(item, request, sent, ifMatch, bySync, saving: null, cancellationToken);

    /// <param name="saving">Called with the item's record before and after the change, when it's about to be saved.</param>
    private async Task<CmdbResult<VersionedConfigurationItem>> ReplaceAsync(
        ConfigurationItem item, UpdateConfigurationItemRequest request, IReadOnlySet<string>? sent, string? ifMatch, bool bySync,
        Action<JsonObject, JsonObject>? saving, CancellationToken cancellationToken)
    {
        var id = item.Id;
        if (!string.IsNullOrWhiteSpace(ifMatch) && (!EntityTag.TryParse(ifMatch, out var expected) || expected != item.Version))
        {
            LogConflict(logger, id);
            return CmdbError.PreconditionFailed;
        }

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var (name, description) = ValidateText(request.Name, request.Description, errors);
        ValidateStatus(request.Status, errors);
        await ValidateGroupAsync(request.OwnerGroupId, errors, cancellationToken);
        if (errors.Count > 0)
        {
            return CmdbError.Invalid(errors);
        }

        var previous = ToRecord(item);
        var now = timeProvider.GetUtcNow();
        var writer = await WriterAsync(cancellationToken);
        var settled = new FieldPrecedence(item, await OrderForAsync(item, writer, cancellationToken))
            .Resolve(request with { Name = name, Description = description }, writer, sent, bySync);
        if (settled.Withheld.Count > 0)
        {
            var fields = string.Join(", ", settled.Withheld);
            if (!bySync)
            {
                return CmdbError.Forbidden($"Other sources set these fields, and the type's order of precedence doesn't let you change or clear them: {fields}.");
            }

            LogWithheld(logger, id, writer, fields);
        }

        // The settled request always has a status.
        item.Update(settled.Request.Name!, settled.Request.Description, settled.Request.Status!.Value, settled.Request.OwnerGroupId, settled.Request.Ext!, now);
        if (await PrepareAsync(item, previous, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        // Sync tools resend unchanged items; those save nothing and raise no event.
        var changed = ChangedFields(previous, ToRecord(item));
        var owners = FieldPrecedence.Prune(settled.FieldSources, item.Ext);
        var ownersChanged = !JsonNode.DeepEquals(owners, item.FieldSources);
        var link = bySync ? item.SourceOf(ClientIdOf(writer)) : null;
        if (changed.Count == 0)
        {
            var entry = db.Entry(item);
            entry.CurrentValues.SetValues(entry.OriginalValues);
            entry.State = EntityState.Unchanged;
            LogUnchanged(logger, id);

            // Only the sighting and who holds the fields are saved: no event, and no audit entry since those columns aren't audited.
            var seen = link is not null && item.MarkSeen(link, now, always: false);
            if (ownersChanged)
            {
                item.SetFieldSources(owners);
            }

            if (!seen && !ownersChanged)
            {
                return await ToVersionedAsync(item, cancellationToken);
            }
        }
        else
        {
            item.SetFieldSources(owners);
            if (link is not null)
            {
                item.MarkSeen(link, now, always: true);
            }
            else if (changed.Contains("status"))
            {
                item.KeepStatus();
            }

            saving?.Invoke(previous, ToRecord(item));
            db.EnqueueEvent(CmdbEvents.Updated, new CmdbEvents.UpdatedPayload(item.Id, item.TypeKey, changed, item.Status.ToString()), now);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            LogConflict(logger, id);
            return CmdbError.PreconditionFailed;
        }

        if (changed.Count > 0)
        {
            LogUpdated(logger, id, item.Status);
        }

        return await ToVersionedAsync(item, cancellationToken);
    }

    public async Task<CmdbResult<IReadOnlyList<RelationshipDto>>> ListRelationshipsAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!await db.Items.AnyAsync(i => i.Id == id, cancellationToken))
        {
            return CmdbError.NotFound;
        }

        // Bounded by the highest limit, not the current one: lowering the limit mustn't hide relationships that already exist.
        const int limit = CmdbOptions.HighestMaxRelationshipsPerItem;
        var outgoing = await db.Relationships.AsNoTracking().Where(r => r.SourceId == id)
            .Join(db.Items, r => r.TargetId, i => i.Id, (r, i) => new { r.Id, r.Kind, Direction = RelationshipDirection.Outgoing, Other = new ConfigurationItemSummaryDto(i.Id, i.TypeKey, i.Name, i.Status, i.UpdatedAt, i.LastSeenAt), r.CreatedAt })
            .OrderBy(r => r.Id).Take(limit)
            .ToListAsync(cancellationToken);
        var incoming = await db.Relationships.AsNoTracking().Where(r => r.TargetId == id)
            .Join(db.Items, r => r.SourceId, i => i.Id, (r, i) => new { r.Id, r.Kind, Direction = RelationshipDirection.Incoming, Other = new ConfigurationItemSummaryDto(i.Id, i.TypeKey, i.Name, i.Status, i.UpdatedAt, i.LastSeenAt), r.CreatedAt })
            .OrderBy(r => r.Id).Take(limit)
            .ToListAsync(cancellationToken);
        return outgoing.Concat(incoming)
            .OrderBy(r => r.Direction).ThenBy(r => r.Kind).ThenBy(r => r.Other.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r => new RelationshipDto(r.Id, r.Kind, r.Direction, r.Other, r.CreatedAt))
            .ToList();
    }

    public async Task<CmdbResult<RelationshipDto>> AddRelationshipAsync(Guid sourceId, CreateRelationshipRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var source = await db.Items.AsNoTracking().SingleOrDefaultAsync(i => i.Id == sourceId, cancellationToken);
        if (source is null)
        {
            return CmdbError.NotFound;
        }

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (request.Kind is not { } kind || !Enum.IsDefined(kind))
        {
            Add(errors, "kind", $"Kind must be one of {string.Join(", ", Enum.GetNames<RelationshipKind>())}.");
        }

        ConfigurationItem? target = null;
        if (request.TargetId is not { } targetId)
        {
            Add(errors, "targetId", "A target item is required.");
        }
        else if (targetId == sourceId)
        {
            Add(errors, "targetId", "An item can't be related to itself.");
        }
        else if ((target = await db.Items.AsNoTracking().SingleOrDefaultAsync(i => i.Id == targetId, cancellationToken)) is null)
        {
            Add(errors, "targetId", "The target item doesn't exist.");
        }

        if (errors.Count > 0)
        {
            return CmdbError.Invalid(errors);
        }

        if (source.Status == CiStatus.Retired || target!.Status == CiStatus.Retired)
        {
            return CmdbError.Conflict("Retired items can't gain relationships.");
        }

        var max = await settings.GetAsync(CmdbSettings.MaxRelationshipsPerItem, cancellationToken);
        var otherId = target.Id;
        if (await db.Relationships.CountAsync(r => r.SourceId == sourceId || r.TargetId == sourceId, cancellationToken) >= max
            || await db.Relationships.CountAsync(r => r.SourceId == otherId || r.TargetId == otherId, cancellationToken) >= max)
        {
            return CmdbError.Conflict($"An item can have at most {max} relationships. Remove some first.");
        }

        var relationship = new CiRelationship(OrderedIds.Next(timeProvider.GetUtcNow()), sourceId, request.Kind!.Value, target.Id, timeProvider.GetUtcNow());
        db.Relationships.Add(relationship);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return CmdbError.Conflict("These items already have that relationship.");
        }

        LogRelated(logger, sourceId, relationship.Kind, target.Id);
        return new RelationshipDto(relationship.Id, relationship.Kind, RelationshipDirection.Outgoing,
            new ConfigurationItemSummaryDto(target.Id, target.TypeKey, target.Name, target.Status, target.UpdatedAt, target.LastSeenAt), relationship.CreatedAt);
    }

    public async Task<bool> RemoveRelationshipAsync(Guid relationshipId, CancellationToken cancellationToken)
    {
        var removed = await db.Relationships.SingleOrDefaultAsync(r => r.Id == relationshipId, cancellationToken);
        if (removed is null)
        {
            return false;
        }

        // Removed through the change tracker so the audit log records it.
        db.Relationships.Remove(removed);
        await db.SaveChangesAsync(cancellationToken);
        LogUnrelated(logger, removed.SourceId, removed.Kind, removed.TargetId);
        return true;
    }

    /// <summary>Runs the type's rules and validates extension fields; rules can only change <c>ext</c> on this family.</summary>
    private async Task<CmdbError?> PrepareAsync(ConfigurationItem item, JsonObject? previous, CancellationToken cancellationToken)
    {
        var prepared = await schemas.PrepareAsync(item.TypeKey, ToRecord(item), previous, cancellationToken);
        if (!prepared.IsValid)
        {
            return new CmdbError(CmdbErrorKind.Validation, prepared.Errors
                .GroupBy(e => e.Path, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray(), StringComparer.Ordinal));
        }

        if (prepared.Record["ext"] is JsonObject ext)
        {
            item.Update(item.Name, item.Description, item.Status, item.OwnerGroupId, ext.DeepClone().AsObject(), item.UpdatedAt);
        }

        return null;
    }

    private async Task<TypeSchemaInfo?> ResolveTypeAsync(string? typeKey, Dictionary<string, List<string>> errors, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(typeKey))
        {
            Add(errors, "typeKey", "Type is required.");
            return null;
        }

        var type = await schemas.GetTypeAsync(typeKey, cancellationToken);
        if (type is null)
        {
            Add(errors, "typeKey", $"Type '{typeKey}' does not exist.");
        }
        else if (type.Family != BaseFamily.ConfigurationItem)
        {
            Add(errors, "typeKey", $"'{type.Name}' is not a configuration item type.");
        }
        else if (type.IsAbstract)
        {
            Add(errors, "typeKey", $"'{type.Name}' is abstract; choose a concrete type.");
        }

        return errors.ContainsKey("typeKey") ? null : type;
    }

    // JSON numbers bind to any enum value, so check it's one we know.
    private static void ValidateStatus(CiStatus? status, Dictionary<string, List<string>> errors)
    {
        if (status is { } value && !Enum.IsDefined(value))
        {
            Add(errors, "status", $"Status must be one of {string.Join(", ", Enum.GetNames<CiStatus>())}.");
        }
    }

    private async Task ValidateGroupAsync(Guid? groupId, Dictionary<string, List<string>> errors, CancellationToken cancellationToken)
    {
        if (groupId is { } id && !(await directory.GetGroupsAsync([id], cancellationToken)).ContainsKey(id))
        {
            Add(errors, "ownerGroupId", "The group doesn't exist.");
        }
    }

    internal static (string? Name, string? Description) ValidateText(string? name, string? description, Dictionary<string, List<string>> errors)
    {
        var cleanName = name?.Trim();
        if (string.IsNullOrEmpty(cleanName))
        {
            Add(errors, "name", "A name is required.");
        }
        else if (cleanName.Length > ConfigurationItem.NameMaxLength)
        {
            Add(errors, "name", $"Names can be at most {ConfigurationItem.NameMaxLength} characters.");
        }
        else if (cleanName.Any(char.IsControl))
        {
            Add(errors, "name", "Names can't contain control characters or line breaks.");
        }

        var cleanDescription = string.IsNullOrWhiteSpace(description) ? null : description.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        if (cleanDescription is { Length: > ConfigurationItem.DescriptionMaxLength })
        {
            Add(errors, "description", $"Descriptions can be at most {ConfigurationItem.DescriptionMaxLength} characters.");
        }
        else if (cleanDescription is not null && cleanDescription.Any(c => char.IsControl(c) && c is not ('\n' or '\t')))
        {
            Add(errors, "description", "Descriptions can't contain control characters other than line breaks and tabs.");
        }

        return (cleanName, cleanDescription);
    }

    private static void Add(Dictionary<string, List<string>> errors, string field, string message)
    {
        if (!errors.TryGetValue(field, out var list))
        {
            errors[field] = list = [];
        }

        list.Add(message);
    }

    internal static JsonObject ToRecord(ConfigurationItem i) => new()
    {
        ["typeKey"] = i.TypeKey,
        ["name"] = i.Name,
        ["description"] = i.Description,
        ["status"] = i.Status.ToString(),
        ["ownerGroupId"] = i.OwnerGroupId?.ToString(),
        ["ext"] = i.Ext.DeepClone(),
    };

    /// <summary>The record fields (camelCase, as in events) that differ; extension fields count as one, <c>ext</c>.</summary>
    internal static List<string> ChangedFields(JsonObject before, JsonObject after) =>
        [.. after.Select(p => p.Key).Where(key => key != "typeKey" && !JsonNode.DeepEquals(before[key], after[key]))];

    private sealed record ItemRow(ConfigurationItemListItemDto Item, Guid? OwnerGroupId);

    private static readonly System.Linq.Expressions.Expression<Func<ConfigurationItem, ItemRow>> ListRow = i => new ItemRow(
        new ConfigurationItemListItemDto(
            i.Id, i.TypeKey, i.Name, i.Status, i.UpdatedAt, i.LastSeenAt, i.Description, null, i.Ext, i.ExternalSource, i.ExternalId, i.CreatedAt, i.MissingSince),
        i.OwnerGroupId);

    private async Task<IReadOnlyList<ConfigurationItemListItemDto>> ToListItemsAsync(List<ItemRow> rows, CancellationToken cancellationToken)
    {
        var ids = rows.Select(r => r.OwnerGroupId).OfType<Guid>().Distinct().ToList();
        if (ids.Count == 0)
        {
            return [.. rows.Select(r => r.Item)];
        }

        var groups = await directory.GetGroupsAsync(ids, cancellationToken);
        return [.. rows.Select(r => r.OwnerGroupId is { } id ? r.Item with { OwnerGroup = new CiGroupDto(id, groups.GetValueOrDefault(id)?.Name ?? "Unknown group") } : r.Item)];
    }

    private async Task<VersionedConfigurationItem> ToVersionedAsync(ConfigurationItem item, CancellationToken cancellationToken)
    {
        CiGroupDto? group = null;
        if (item.OwnerGroupId is { } groupId)
        {
            var groups = await directory.GetGroupsAsync([groupId], cancellationToken);
            group = new CiGroupDto(groupId, groups.TryGetValue(groupId, out var g) ? g.Name : "Unknown group");
        }

        return new VersionedConfigurationItem(
            new ConfigurationItemDto(item.Id, item.TypeKey, item.CoreTypeKey, item.Name, item.Description, item.Status, group, item.Ext.DeepClone().AsObject(),
                item.ExternalSource, item.ExternalId, item.CreatedAt, item.UpdatedAt, item.LastSeenAt, item.MissingSince,
                [.. item.Sources.OrderBy(s => s.LinkedAt).ThenBy(s => s.Source, StringComparer.Ordinal).Select(s => new CiSourceDto(s.Source, s.ExternalId, s.LinkedAt, s.LastSeenAt, s.MissingSince))],
                item.FieldSources.ToDictionary(p => p.Key, p => (string)p.Value!, StringComparer.Ordinal)),
            item.Version);
    }

    [LoggerMessage(EventId = 12000, Level = LogLevel.Information, Message = "Created configuration item {ItemId} of type {TypeKey}")]
    private static partial void LogCreated(ILogger logger, Guid itemId, string typeKey);

    [LoggerMessage(EventId = 12001, Level = LogLevel.Information, Message = "Updated configuration item {ItemId} ({Status})")]
    private static partial void LogUpdated(ILogger logger, Guid itemId, CiStatus status);

    [LoggerMessage(EventId = 12005, Level = LogLevel.Debug, Message = "Configuration item {ItemId} unchanged; nothing saved")]
    private static partial void LogUnchanged(ILogger logger, Guid itemId);

    [LoggerMessage(EventId = 12002, Level = LogLevel.Information, Message = "Concurrency conflict on configuration item {ItemId}")]
    private static partial void LogConflict(ILogger logger, Guid itemId);

    [LoggerMessage(EventId = 12003, Level = LogLevel.Information, Message = "Related configuration item {SourceId} {Kind} {TargetId}")]
    private static partial void LogRelated(ILogger logger, Guid sourceId, RelationshipKind kind, Guid targetId);

    [LoggerMessage(EventId = 12004, Level = LogLevel.Information, Message = "Removed relationship {SourceId} {Kind} {TargetId}")]
    private static partial void LogUnrelated(ILogger logger, Guid sourceId, RelationshipKind kind, Guid targetId);
}
