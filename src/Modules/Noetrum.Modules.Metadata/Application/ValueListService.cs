using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.SharedKernel.Domain;
using static Noetrum.Modules.Metadata.Application.MetadataChecks;

namespace Noetrum.Modules.Metadata.Application;

/// <summary>
/// Manages value lists. Values are never removed (only deactivated) so stored records stay valid, and a
/// list in use can't be deleted. Changes are checked against every lifecycle that uses the list.
/// </summary>
public sealed partial class ValueListService(
    MetadataDbContext db,
    TypeRegistry registry,
    IEnumerable<IValueListUsage> usageReports,
    TimeProvider timeProvider,
    ILogger<ValueListService> logger)
{
    public const int MaxValues = 500;
    public const int MaxLabelLength = 100;

    public async Task<IReadOnlyList<ValueListSummaryDto>> ListAsync(CancellationToken cancellationToken)
    {
        var hierarchy = await registry.GetAsync(cancellationToken);
        return [.. hierarchy.Lists.Select(l => l.ToSummary())];
    }

    public async Task<VersionedValueList?> GetAsync(string key, CancellationToken cancellationToken)
    {
        var hierarchy = await registry.GetAsync(cancellationToken);
        if (CoreValueLists.All.FirstOrDefault(l => l.Key == key) is { } core)
        {
            return new VersionedValueList(core.ToDto(hierarchy.ListUsages(key)), null);
        }

        // Read from the database rather than the cached hierarchy so the body and the ETag always match.
        var list = await db.ValueLists.AsNoTracking().Include(l => l.Items).SingleOrDefaultAsync(l => l.Key == key, cancellationToken);
        return list is null ? null : new VersionedValueList(ListSnapshot.From(list).ToDto(hierarchy.ListUsages(key)), list.Version);
    }

    public async Task<MetadataResult<VersionedValueList>> CreateAsync(CreateValueListRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var planned = PlanList(request, await registry.GetAsync(cancellationToken));
        if (planned.Value is not { } list)
        {
            return planned.Error!;
        }

        if (await db.ValueLists.AnyAsync(l => l.Key == request.Key, cancellationToken))
        {
            return ListExists(request.Key);
        }

        db.ValueLists.Add(list);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // A concurrent create with the same key won the unique index.
            if (!await db.ValueLists.AsNoTracking().AnyAsync(l => l.Key == request.Key, cancellationToken))
            {
                throw;
            }

            return ListExists(request.Key);
        }

        registry.Invalidate();

        LogListCreated(logger, list.Key, list.Items.Count);
        return MetadataResult.Success((await GetAsync(list.Key, cancellationToken))!);
    }

    /// <summary>Validates a new list against <paramref name="hierarchy"/> and builds it, without saving.</summary>
    internal MetadataResult<ValueList> PlanList(CreateValueListRequest request, TypeHierarchy hierarchy)
    {
        if (Invalid(ValidateKey(request.Key, "key"), ValidateText(request.Name, "name", 100, required: true), ValidateText(request.Description, "description", 1000, required: false)) is { } invalid)
        {
            return invalid;
        }

        if (ValidateItems(request.Items, existingKeys: []) is { } badItems)
        {
            return badItems;
        }

        if (hierarchy.TryGetList(request.Key, out _))
        {
            return ListExists(request.Key);
        }

        var list = new ValueList(NewId(), request.Key, request.Name.Trim()) { Description = request.Description?.Trim() };
        foreach (var (item, index) in request.Items!.Select((item, index) => (item, index)))
        {
            list.Items.Add(NewItem(list.Id, item, index));
        }

        return MetadataResult.Success(list);
    }

    /// <summary>Validates new contents for a tracked list against <paramref name="hierarchy"/> and applies them, without saving.</summary>
    internal MetadataError? ApplyUpdate(ValueList list, UpdateValueListRequest request, TypeHierarchy hierarchy)
    {
        if (Invalid(ValidateText(request.Name, "name", 100, required: true), ValidateText(request.Description, "description", 1000, required: false)) is { } invalid)
        {
            return invalid;
        }

        if (ValidateItems(request.Items, [.. list.Items.Select(i => i.Key)]) is { } badItems)
        {
            return badItems;
        }

        var candidate = new ListSnapshot(list.Key, request.Name.Trim(), request.Description?.Trim(), isCore: false,
            request.Items!.Select((i, index) => new ListValue(i.Key, i.Label.Trim(), SortOrderOf(i, index), i.IsActive, i.StateCategory, i.ParentKey)));
        if (CheckLifecyclesStillValid(hierarchy, list.Items, candidate) is { } broken)
        {
            return broken;
        }

        list.Name = candidate.Name;
        list.Description = candidate.Description;
        var byKey = list.Items.ToDictionary(i => i.Key, StringComparer.Ordinal);
        foreach (var (item, index) in request.Items!.Select((item, index) => (item, index)))
        {
            if (byKey.TryGetValue(item.Key, out var existing))
            {
                existing.Label = item.Label.Trim();
                existing.SortOrder = SortOrderOf(item, index);
                existing.IsActive = item.IsActive;
                existing.StateCategory = item.StateCategory;
                existing.ParentKey = item.ParentKey;
                if (item.Translations is not null)
                {
                    existing.Translations = Translations.ToStored(item.Translations);
                }
            }
            else
            {
                list.Items.Add(NewItem(list.Id, item, index));
            }
        }

        return null;
    }

    private static MetadataError ListExists(string key) => MetadataError.Conflict("key", $"A value list with key '{key}' already exists.");

    public async Task<MetadataResult<VersionedValueList>> UpdateAsync(string key, UpdateValueListRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (found, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (found is not { } list)
        {
            return error!;
        }

        if (ApplyUpdate(list, request, await registry.GetAsync(cancellationToken)) is { } invalid)
        {
            return invalid;
        }

        // Item changes don't touch the list row, so force an UPDATE of it: that is what moves the ETag and
        // makes the database reject a concurrent writer holding the old one.
        db.Entry(list).Property(l => l.Name).IsModified = true;
        if (await SaveAsync(key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogListUpdated(logger, key, list.Items.Count);
        return MetadataResult.Success((await GetAsync(key, cancellationToken))!);
    }

    /// <summary>
    /// Changes an admin-defined list's key, moving the fields and lifecycles that use it in the same transaction.
    /// Stored records hold value keys, not list keys, so they are unaffected. Lists behind built-in fields keep
    /// their keys because the code refers to them. This is also how an administrator clears a key that a new
    /// release wants for a built-in list (see the upgrade check in the README).
    /// </summary>
    public async Task<MetadataResult<VersionedValueList>> RenameAsync(string key, RenameValueListRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (list, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (Invalid(ValidateKey(request.Key, "key")) is { } invalid)
        {
            return invalid;
        }

        if (CoreTypeFields.ListBindings.Where(b => b.Field.ListKey == key).Select(b => $"{b.CoreTypeKey}.{b.Field.Path}").FirstOrDefault() is { } builtIn)
        {
            return MetadataError.Conflict("key", $"Value list '{key}' is behind the built-in field {builtIn}, so its key can't change.");
        }

        if (ReservedLists.UsedBy(key).FirstOrDefault() is { } reserved)
        {
            return MetadataError.Conflict("key", $"Value list '{key}' holds {reserved}, so its key can't change.");
        }

        // Only this module's fields and lifecycles move with the key; anything else would be left pointing at nothing.
        if (request.Key != key && await ReportedUsagesAsync(key, cancellationToken) is { Count: > 0 } elsewhere)
        {
            return MetadataError.Conflict("key", $"Value list '{key}' is in use by {string.Join(", ", elsewhere)}, so its key can't change.");
        }

        if (request.Key == key)
        {
            return MetadataResult.Success((await GetAsync(key, cancellationToken))!);
        }

        var hierarchy = await registry.GetAsync(cancellationToken);
        if (hierarchy.TryGetList(request.Key, out _) || await db.ValueLists.AnyAsync(l => l.Key == request.Key, cancellationToken))
        {
            return MetadataError.Conflict("key", $"A value list with key '{request.Key}' already exists.");
        }

        var fields = await db.Fields.Where(f => f.ListKey == key).ToListAsync(cancellationToken);
        var lifecycles = await db.Lifecycles.Where(l => l.StatusListKey == key).ToListAsync(cancellationToken);
        list!.Rename(request.Key);
        fields.ForEach(f => f.ListKey = request.Key);
        lifecycles.ForEach(l => l.StatusListKey = request.Key);

        try
        {
            if (await SaveAsync(key, cancellationToken) is { } conflict)
            {
                return conflict;
            }
        }
        catch (DbUpdateException)
        {
            // A concurrent create or rename took the key first.
            if (!await db.ValueLists.AsNoTracking().AnyAsync(l => l.Key == request.Key && l.Id != list.Id, cancellationToken))
            {
                throw;
            }

            return MetadataError.Conflict("key", $"A value list with key '{request.Key}' already exists.");
        }

        LogListRenamed(logger, key, request.Key, fields.Count, lifecycles.Count);
        return MetadataResult.Success((await GetAsync(request.Key, cancellationToken))!);
    }

    public async Task<MetadataResult<bool>> DeleteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        var (list, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        // Check the database as well as the cached model, to catch a field or lifecycle added a moment ago.
        var usages = (await registry.GetAsync(cancellationToken)).ListUsages(key).ToList();
        usages.AddRange(await db.Fields.AsNoTracking().Where(f => f.ListKey == key).Select(f => "field " + f.TypeKey + "." + f.Key).ToListAsync(cancellationToken));
        usages.AddRange(await db.Lifecycles.AsNoTracking().Where(l => l.StatusListKey == key).Select(l => "lifecycle of " + l.TypeKey).ToListAsync(cancellationToken));
        usages.AddRange(await ReportedUsagesAsync(key, cancellationToken));
        usages = [.. usages.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        if (usages.Count > 0)
        {
            return MetadataError.Conflict("key", $"Value list '{key}' is in use by {string.Join(", ", usages)}.");
        }

        db.ValueLists.Remove(list!);
        if (await SaveAsync(key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogListDeleted(logger, key);
        return MetadataResult.Success(true);
    }

    /// <summary>What other modules use the list for.</summary>
    private async Task<List<string>> ReportedUsagesAsync(string key, CancellationToken cancellationToken)
    {
        var usages = new List<string>();
        foreach (var report in usageReports)
        {
            usages.AddRange(await report.GetUsagesAsync(key, cancellationToken));
        }

        return usages;
    }

    private async Task<(ValueList? List, MetadataError? Error)> FindForWriteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        if (CoreValueLists.All.Any(l => l.Key == key))
        {
            return (null, MetadataError.Conflict("key", $"'{key}' is a built-in list and can't be changed. Create a list and point fields or lifecycles at it instead."));
        }

        var list = await db.ValueLists.Include(l => l.Items).SingleOrDefaultAsync(l => l.Key == key, cancellationToken);
        if (list is null)
        {
            return (null, MetadataError.NotFound($"Value list '{key}' does not exist."));
        }

        if (CheckIfMatch(ifMatch, list.Version) is { } precondition)
        {
            LogListConflict(logger, key);
            return (null, precondition);
        }

        // The list was loaded at the If-Match version, so the UPDATE/DELETE's "WHERE xmin = ..." catches a concurrent write.
        return (list, null);
    }

    private async Task<MetadataError?> SaveAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            LogListConflict(logger, key);
            return MetadataError.PreconditionFailed;
        }

        registry.Invalidate();
        return null;
    }

    private static MetadataError? ValidateItems(IReadOnlyList<ValueListItemRequest>? items, IReadOnlyCollection<string> existingKeys)
    {
        if (items is null || items.Count == 0 || items.Count > MaxValues)
        {
            return MetadataError.Invalid("items", $"A list needs between 1 and {MaxValues} values.");
        }

        var checks = new List<(string Field, string Message)?>();
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            checks.Add(ValidateValueKey(item?.Key, $"items[{i}].key"));
            checks.Add(ValidateText(item?.Label, $"items[{i}].label", MaxLabelLength, required: true));
            checks.Add(Disallowed(item?.StateCategory is { } category && !Enum.IsDefined(category), $"items[{i}].stateCategory", "Unknown state category."));
            checks.Add(item?.ParentKey is null ? null : ValidateValueKey(item.ParentKey, $"items[{i}].parentKey"));
            checks.AddRange(Translations.Check(item?.Translations, $"items[{i}]"));
        }

        if (Invalid([.. checks]) is { } invalid)
        {
            return invalid;
        }

        if (items.Select(i => i.Key).Distinct(StringComparer.Ordinal).Count() != items.Count)
        {
            return MetadataError.Invalid("items", "Each value key may appear once.");
        }

        // Dependent values may repeat a label under different parents ("Other" under each category).
        if (items.Select(i => (i.ParentKey, Label: i.Label.Trim().ToUpperInvariant())).Distinct().Count() != items.Count)
        {
            return MetadataError.Invalid("items", "Each label may appear once (per parent value).");
        }

        var removed = existingKeys.Except(items.Select(i => i.Key), StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return removed.Count == 0
            ? null
            : MetadataError.Invalid("items", $"Values can't be removed because records may use them; deactivate them instead: {string.Join(", ", removed)}.");
    }

    private static MetadataError? CheckLifecyclesStillValid(TypeHierarchy hierarchy, IEnumerable<ValueListItem> current, ListSnapshot candidate)
    {
        var users = hierarchy.Types.Select(t => t.Key)
            .Where(k => hierarchy.TryGetDeclaredLifecycle(k, out var l) && l.Statuses.Key == candidate.Key)
            .ToList();
        if (users.Count == 0)
        {
            return null;
        }

        // Stored records carry their status's category for SLA and reporting, so it can't change under them.
        // To recategorise, add a new status and deactivate the old one.
        var recategorised = current
            .Where(i => candidate.TryGet(i.Key, out var next) && next.StateCategory != i.StateCategory)
            .Select(i => i.Key)
            .Order(StringComparer.Ordinal)
            .ToList();
        if (recategorised.Count > 0)
        {
            return MetadataError.Invalid("items", $"The lifecycle of '{users[0]}' uses this list, so its statuses' state categories can't change: {string.Join(", ", recategorised)}. Add a new status and deactivate the old one instead.");
        }

        foreach (var typeKey in users)
        {
            hierarchy.TryGetDeclaredLifecycle(typeKey, out var lifecycle);
            if (LifecycleChecks.Validate(candidate, lifecycle.InitialStatus, lifecycle.Transitions) is { } problem)
            {
                return MetadataError.Invalid("items", $"The lifecycle of '{typeKey}' uses this list: {problem.Message}");
            }
        }

        return null;
    }

    private static int SortOrderOf(ValueListItemRequest item, int index) => item.SortOrder ?? (index + 1) * 10;

    private ValueListItem NewItem(Guid listId, ValueListItemRequest item, int index) =>
        new(NewId(), listId, item.Key, item.Label.Trim())
        {
            SortOrder = SortOrderOf(item, index),
            IsActive = item.IsActive,
            StateCategory = item.StateCategory,
            ParentKey = item.ParentKey,
            Translations = Translations.ToStored(item.Translations),
        };

    private Guid NewId() => OrderedIds.Next(timeProvider.GetUtcNow());

    [LoggerMessage(EventId = 3210, Level = LogLevel.Information, Message = "Created value list {ListKey} with {Count} values")]
    private static partial void LogListCreated(ILogger logger, string listKey, int count);

    [LoggerMessage(EventId = 3211, Level = LogLevel.Information, Message = "Updated value list {ListKey}; it now has {Count} values")]
    private static partial void LogListUpdated(ILogger logger, string listKey, int count);

    [LoggerMessage(EventId = 3212, Level = LogLevel.Information, Message = "Deleted value list {ListKey}")]
    private static partial void LogListDeleted(ILogger logger, string listKey);

    [LoggerMessage(EventId = 3214, Level = LogLevel.Information, Message = "Renamed value list {ListKey} to {NewKey}, moving {FieldCount} fields and {LifecycleCount} lifecycles")]
    private static partial void LogListRenamed(ILogger logger, string listKey, string newKey, int fieldCount, int lifecycleCount);

    [LoggerMessage(EventId = 3213, Level = LogLevel.Information, Message = "Concurrency conflict on value list {ListKey}")]
    private static partial void LogListConflict(ILogger logger, string listKey);
}
