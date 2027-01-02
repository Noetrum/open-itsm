using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.Metadata.Application;

/// <summary>
/// Exports admin-defined metadata as a package and imports packages. By default an import only adds: new lists,
/// types, fields, rules and lifecycles, and new or relabelled values on existing lists. Anything else that differs
/// is a conflict. In <see cref="PackageImportMode.Update"/> mode entries that differ take the package's definition,
/// within what their update endpoints allow; nothing is deleted. Every entry is checked as the API call that
/// creates it would check it, against the metadata as it will be after the entries before it. The host adds the other
/// modules' configuration and saves it all in one transaction or not at all.
/// </summary>
public sealed partial class MetadataPackageService(
    MetadataDbContext db,
    TypeRegistry registry,
    MetadataService metadata,
    ValueListService valueLists,
    LifecycleService lifecycles,
    ILogger<MetadataPackageService> logger)
{
    public const int MaxLists = 200;
    public const int MaxTypes = 500;
    public const int MaxFields = 2000;
    public const int MaxRules = 2000;

    /// <summary>What records' values depend on, so it stays as created. Named as in <see cref="FieldDifferences"/>.</summary>
    private static readonly string[] PermanentFieldParts = ["type", "referenceTypeKey", "listKey"];

    public async Task<MetadataPackage> ExportAsync(CancellationToken cancellationToken)
    {
        var state = await LoadAsync(tracked: false, cancellationToken);
        var hierarchy = state.Hierarchy();

        var declaring = state.Fields.Select(f => f.TypeKey)
            .Concat(state.Rules.Select(r => r.TypeKey))
            .Concat(state.Lifecycles.Select(l => l.TypeKey))
            .Concat(state.Types.Select(t => t.Key))
            .ToHashSet(StringComparer.Ordinal);

        // Parents before children, so the package imports in order.
        var types = hierarchy.Types
            .Where(t => declaring.Contains(t.Key))
            .OrderBy(t => hierarchy.Lineage(t.Key).Count)
            .ThenBy(t => t.Key, StringComparer.Ordinal)
            .Select(t => new PackageType(
                t.Key,
                t.IsCore ? null : t.Name,
                t.IsCore ? null : t.ParentKey,
                t.IsCore ? null : t.Description,
                !t.IsCore && t.IsAbstract,
                [.. hierarchy.TryResolve(t.Key, out var resolved) ? resolved.Fields.Where(f => f.TypeKey == t.Key).Select(ToRequest) : []],
                [.. hierarchy.DeclaredRules(t.Key).OrderBy(r => r.RuleKey, StringComparer.Ordinal).Select(ToRequest)],
                hierarchy.TryGetDeclaredLifecycle(t.Key, out var lifecycle) ? ToRequest(lifecycle) : null))
            .ToList();

        var lists = state.Lists.OrderBy(l => l.Key, StringComparer.Ordinal).Select(ToRequest).ToList();
        LogExported(logger, lists.Count, types.Count);
        return new MetadataPackage(MetadataPackage.CurrentFormatVersion, lists, types);
    }

    /// <summary>Checks a package and stages its changes in the context. Nothing is saved until <see cref="SaveAsync"/>.</summary>
    public async Task<MetadataResult<MetadataImportPlan>> PlanAsync(MetadataPackage package, PackageImportMode mode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (CheckShape(package) is { } invalid)
        {
            return invalid;
        }

        var state = await LoadAsync(tracked: true, cancellationToken);
        var knownProblems = state.Hierarchy().Problems.ToHashSet(StringComparer.Ordinal);
        var results = new List<PackageItemResult>();
        var update = mode == PackageImportMode.Update;

        foreach (var list in package.ValueLists ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(ImportList(state, list, update));
        }

        // Parents first in every pass: a child's fields, rules and lifecycle can depend on its parent's.
        var types = OrderTypes(package.Types ?? [], state);
        foreach (var type in types)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(ImportType(state, type, update));
        }

        foreach (var type in types)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.AddRange((type.Fields ?? []).Select(field => ImportField(state, type.Key, field, update)));
        }

        foreach (var type in types)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.AddRange((type.Rules ?? []).Select(rule => ImportRule(state, type.Key, rule, update)));
        }

        foreach (var type in types)
        {
            if (type.Lifecycle is { } lifecycle)
            {
                results.Add(ImportLifecycle(state, type.Key, lifecycle, update));
            }
        }

        // The per-entry checks should catch everything; this is the backstop against a combination they miss.
        var planned = state.Hierarchy();
        results.AddRange(planned.Problems
            .Where(p => !knownProblems.Contains(p))
            .Select(p => new PackageItemResult("package", string.Empty, PackageOutcome.Invalid, [p])));
        return MetadataResult.Success(new MetadataImportPlan(results, planned));
    }

    /// <summary>
    /// Saves what <see cref="PlanAsync"/> planned, in the context's current transaction. Call <see cref="Invalidate"/>
    /// once that transaction has ended.
    /// </summary>
    public async Task<MetadataError?> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.IsUniqueViolation())
        {
            // A unique key or a list's version: someone changed metadata while the package was checked.
            LogImportRaced(logger, ex);
            return MetadataError.Conflict(string.Empty, "Metadata changed while the package was being imported. Try again.");
        }
    }

    /// <summary>Makes this process read the stored metadata again.</summary>
    public void Invalidate() => registry.Invalidate();

    /// <inheritdoc cref="TypeRegistry.Preview"/>
    public IDisposable Preview(MetadataImportPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return registry.Preview(plan.Hierarchy);
    }

    private static MetadataError? CheckShape(MetadataPackage package)
    {
        if (package.FormatVersion != MetadataPackage.CurrentFormatVersion)
        {
            return MetadataError.Invalid("formatVersion", $"Only format version {MetadataPackage.CurrentFormatVersion} is supported.");
        }

        var lists = package.ValueLists ?? [];
        var types = package.Types ?? [];
        if (lists.Any(l => l is null) || types.Any(t => t is null || (t.Fields?.Any(f => f is null) ?? false) || (t.Rules?.Any(r => r is null) ?? false)))
        {
            return MetadataError.Invalid("package", "Entries can't be null.");
        }

        if (lists.Count > MaxLists || types.Count > MaxTypes
            || types.Sum(t => t.Fields?.Count ?? 0) > MaxFields || types.Sum(t => t.Rules?.Count ?? 0) > MaxRules)
        {
            return MetadataError.Invalid("package", $"A package holds at most {MaxLists} lists, {MaxTypes} types, {MaxFields} fields and {MaxRules} rules.");
        }

        // Keys index everything below; their format is checked with each entry.
        if (lists.Any(l => string.IsNullOrWhiteSpace(l.Key)) || types.Any(t => string.IsNullOrWhiteSpace(t.Key)
                || (t.Fields?.Any(f => string.IsNullOrWhiteSpace(f.Key)) ?? false) || (t.Rules?.Any(r => string.IsNullOrWhiteSpace(r.RuleKey)) ?? false)))
        {
            return MetadataError.Invalid("package", "Every list, type, field and rule needs a key.");
        }

        if (Duplicate(lists.Select(l => l.Key)) is { } list)
        {
            return MetadataError.Invalid("valueLists", $"Value list '{list}' appears more than once.");
        }

        if (Duplicate(types.Select(t => t.Key)) is { } type)
        {
            return MetadataError.Invalid("types", $"Type '{type}' appears more than once.");
        }

        return null;
    }

    private static string? Duplicate(IEnumerable<string> keys) =>
        keys.GroupBy(k => k, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1)?.Key;

    /// <summary>New types after the existing or packaged types they derive from; the rest keep package order.</summary>
    private static List<PackageType> OrderTypes(IReadOnlyList<PackageType> types, PackageState state)
    {
        var hierarchy = state.Hierarchy();
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<PackageType>();
        var pending = types.ToList();
        while (pending.Count > 0)
        {
            var ready = pending.Where(t => t.ParentKey is null || hierarchy.TryGet(t.Key, out _) || hierarchy.TryGet(t.ParentKey, out _) || placed.Contains(t.ParentKey)).ToList();
            if (ready.Count == 0)
            {
                // Missing or circular parents: left for the type checks to report.
                ordered.AddRange(pending);
                break;
            }

            ordered.AddRange(ready);
            placed.UnionWith(ready.Select(t => t.Key));
            pending.RemoveAll(ready.Contains);
        }

        return ordered;
    }

    private PackageItemResult ImportList(PackageState state, CreateValueListRequest request, bool update)
    {
        const string Kind = "valueList";
        var key = request.Key ?? string.Empty;
        if (CoreValueLists.All.Any(l => l.Key == key))
        {
            return Result(Kind, key, PackageOutcome.Conflict, $"'{key}' is a built-in list.");
        }

        if (state.Lists.FirstOrDefault(l => l.Key == key) is not { } existing)
        {
            var planned = valueLists.PlanList(request, state.Hierarchy());
            if (planned.Value is not { } list)
            {
                return Failed(Kind, key, planned.Error!);
            }

            db.ValueLists.Add(list);
            state.Lists.Add(list);
            return Result(Kind, key, PackageOutcome.Created);
        }

        // Only new values and new labels are imported. Anything else about the list or its values decides how
        // stored records are read (a status's state category, a value being offered), so it isn't overwritten.
        var items = request.Items ?? [];
        if (items.Any(i => i is null))
        {
            return Result(Kind, key, PackageOutcome.Invalid, "items: Values can't be null.");
        }

        if (Duplicate(items.Select(i => i.Key ?? string.Empty)) is { } repeated)
        {
            return Result(Kind, key, PackageOutcome.Invalid, $"items: Value '{repeated}' appears more than once.");
        }

        var byKey = existing.Items.ToDictionary(i => i.Key, StringComparer.Ordinal);
        var differences = new List<string>();
        AddIf(differences, !SameText(existing.Name, request.Name), "name");
        AddIf(differences, !SameText(existing.Description, request.Description), "description");
        differences.AddRange(items
            .Where(i => i.Key is not null && byKey.TryGetValue(i.Key, out var current) && !SameAttributes(current, i))
            .Select(i => $"value {i.Key}"));
        if (differences.Count > 0 && !update)
        {
            return Result(Kind, key, PackageOutcome.Conflict,
                $"Differs from this environment's: {string.Join(", ", differences)}. Only new values and labels are imported.");
        }

        var added = items.Where(i => i.Key is null || !byKey.ContainsKey(i.Key)).ToList();
        var packaged = items.Where(i => i.Key is not null && byKey.ContainsKey(i.Key)).ToDictionary(i => i.Key, StringComparer.Ordinal);
        var relabelled = packaged.Values.Where(i => !SameText(byKey[i.Key].Label, i.Label)).Select(i => $"label of {i.Key}").ToList();
        relabelled.AddRange(packaged.Values.Where(i => ChangesTranslations(byKey[i.Key].Translations, i.Translations)).Select(i => $"translations of {i.Key}"));
        if (differences.Count == 0 && added.Count == 0 && relabelled.Count == 0)
        {
            return Result(Kind, key, PackageOutcome.Unchanged);
        }

        // Existing values keep everything but their label (in update mode, everything the package gives); values the
        // package leaves out stay as they are. New values follow the existing ones unless the package orders them.
        var last = existing.Items.Count == 0 ? 0 : existing.Items.Max(i => i.SortOrder);
        var merged = new UpdateValueListRequest(
            update ? request.Name ?? existing.Name : existing.Name,
            update ? request.Description : existing.Description,
            [
                .. existing.Items.OrderBy(i => i.SortOrder).Select(i => packaged.TryGetValue(i.Key, out var p)
                    ? update
                        ? p with { SortOrder = p.SortOrder ?? i.SortOrder }
                        : new ValueListItemRequest(i.Key, p.Label, i.SortOrder, i.IsActive, i.StateCategory, i.ParentKey, p.Translations)
                    : new ValueListItemRequest(i.Key, i.Label, i.SortOrder, i.IsActive, i.StateCategory, i.ParentKey)),
                .. added.Select((i, n) => i with { SortOrder = i.SortOrder ?? last + ((n + 1) * 10) }),
            ]);
        if (valueLists.ApplyUpdate(existing, merged, state.Hierarchy()) is { } error)
        {
            return Failed(Kind, key, error);
        }

        // Item changes alone don't touch the list row; updating it moves the ETag and catches a concurrent edit.
        db.Entry(existing).Property(l => l.Name).IsModified = true;
        return Changed(Kind, key, [.. differences, .. relabelled, .. added.Select(i => $"new value {i.Key}")]);
    }

    private PackageItemResult ImportType(PackageState state, PackageType type, bool update)
    {
        const string Kind = "type";
        var hierarchy = state.Hierarchy();
        if (hierarchy.TryGet(type.Key ?? string.Empty, out var existing))
        {
            if (type.Name is null && type.ParentKey is null)
            {
                return Result(Kind, type.Key!, PackageOutcome.Unchanged);
            }

            var differences = new List<string>();
            AddIf(differences, !SameText(existing.Name, type.Name), "name");
            AddIf(differences, existing.ParentKey != type.ParentKey, "parentKey");
            AddIf(differences, !existing.IsCore && !SameText(existing.Description, type.Description), "description");
            AddIf(differences, existing.IsAbstract != type.IsAbstract, "isAbstract");
            if (differences.Count == 0 || !update)
            {
                return Compared(Kind, type.Key!, differences);
            }

            if (existing.IsCore)
            {
                return Result(Kind, type.Key!, PackageOutcome.Conflict, $"'{type.Key}' is a built-in type here, so it can't change.");
            }

            if (existing.ParentKey != type.ParentKey)
            {
                return Result(Kind, type.Key!, PackageOutcome.Conflict, "What a type is derived from can't be changed once created.");
            }

            var stored = state.Types.Single(t => t.Key == type.Key);
            return MetadataService.ApplyTypeUpdate(stored, new UpdateTypeRequest(type.Name!, type.Description, type.IsAbstract)) is { } error
                ? Failed(Kind, type.Key!, error)
                : Changed(Kind, type.Key!, differences);
        }

        if (type.Name is null || type.ParentKey is null)
        {
            return Result(Kind, type.Key ?? string.Empty, PackageOutcome.Invalid, "This environment has no such type, so the package must give its name and parentKey.");
        }

        var planned = metadata.PlanType(new CreateTypeRequest(type.Key!, type.Name, type.ParentKey, type.Description, type.IsAbstract), hierarchy);
        if (planned.Value is not { } created)
        {
            return Failed(Kind, type.Key ?? string.Empty, planned.Error!);
        }

        db.Types.Add(created);
        state.Types.Add(created);
        return Result(Kind, type.Key!, PackageOutcome.Created);
    }

    private PackageItemResult ImportField(PackageState state, string typeKey, AddFieldRequest request, bool update)
    {
        const string Kind = "field";
        var key = $"{typeKey}.{request.Key}";
        if (state.Fields.FirstOrDefault(f => f.TypeKey == typeKey && f.Key == request.Key) is { } existing)
        {
            var differences = FieldDifferences(ToRequest(existing), request);
            AddIf(differences, request.Translations is not null && !JsonNode.DeepEquals(existing.Translations, Translations.ToStored(request.Translations)), "translations");
            if (differences.Count == 0 || !update)
            {
                return Compared(Kind, key, differences);
            }

            var permanent = differences.Intersect(PermanentFieldParts, StringComparer.Ordinal).ToList();
            if (permanent.Count > 0)
            {
                return Result(Kind, key, PackageOutcome.Conflict, $"A field's {string.Join(", ", permanent)} can't be changed once created.");
            }

            var changed = new UpdateFieldRequest(
                request.Label, request.Description, request.IsRequired, request.RequiredWhen, request.Options, request.MaxLength, request.IsIndexed, request.SortOrder,
                request.Translations);
            return metadata.ApplyFieldUpdate(existing, changed, state.Hierarchy()) is { } error
                ? Failed(Kind, key, error)
                : Changed(Kind, key, differences);
        }

        var planned = metadata.PlanField(typeKey, request, state.Hierarchy());
        if (planned.Value is not { } field)
        {
            return Failed(Kind, key, planned.Error!);
        }

        db.Fields.Add(field);
        state.Fields.Add(field);
        return Result(Kind, key, PackageOutcome.Created);
    }

    private PackageItemResult ImportRule(PackageState state, string typeKey, AddRuleRequest request, bool update)
    {
        const string Kind = "rule";
        var key = $"{typeKey}.{request.RuleKey}";
        if (state.Rules.FirstOrDefault(r => r.TypeKey == typeKey && r.RuleKey == request.RuleKey) is { } existing)
        {
            var differences = RuleDifferences(ToRequest(existing), request);
            if (differences.Count == 0 || !update)
            {
                return Compared(Kind, key, differences);
            }

            if (existing.Kind != request.Kind)
            {
                return Result(Kind, key, PackageOutcome.Conflict, "A rule's kind can't change. Delete the rule here first to import it.");
            }

            return metadata.ApplyRuleUpdate(existing, request, state.Hierarchy()) is { } error
                ? Failed(Kind, key, error)
                : Changed(Kind, key, differences);
        }

        var planned = metadata.PlanRule(typeKey, request, state.Hierarchy());
        if (planned.Value is not { } rule)
        {
            return Failed(Kind, key, planned.Error!);
        }

        db.Rules.Add(rule);
        state.Rules.Add(rule);
        return Result(Kind, key, PackageOutcome.Created);
    }

    private PackageItemResult ImportLifecycle(PackageState state, string typeKey, SetLifecycleRequest request, bool update)
    {
        const string Kind = "lifecycle";
        var hierarchy = state.Hierarchy();
        if (hierarchy.TryGetDeclaredLifecycle(typeKey, out var existing))
        {
            var current = ToRequest(existing);
            var differences = new List<string>();
            AddIf(differences, current.StatusListKey != request.StatusListKey, "statusListKey");
            AddIf(differences, current.InitialStatus != request.InitialStatus, "initialStatus");
            AddIf(differences, !SameTransitions(current.Transitions!, request.Transitions), "transitions");
            if (differences.Count == 0 || !update)
            {
                return Compared(Kind, typeKey, differences);
            }

            var stored = state.Lifecycles.Single(l => l.TypeKey == typeKey);
            return LifecycleService.ApplyUpdate(stored, request, hierarchy) is { } error
                ? Failed(Kind, typeKey, error)
                : Changed(Kind, typeKey, differences);
        }

        var planned = lifecycles.PlanNew(typeKey, request, hierarchy);
        if (planned.Value is not { } lifecycle)
        {
            return Failed(Kind, typeKey, planned.Error!);
        }

        db.Lifecycles.Add(lifecycle);
        state.Lifecycles.Add(lifecycle);
        return Result(Kind, typeKey, PackageOutcome.Created);
    }

    private static List<string> FieldDifferences(AddFieldRequest current, AddFieldRequest packaged)
    {
        var differences = new List<string>();
        AddIf(differences, !SameText(current.Label, packaged.Label), "label");
        AddIf(differences, current.Type != packaged.Type, "type");
        AddIf(differences, !SameText(current.Description, packaged.Description), "description");
        AddIf(differences, current.IsRequired != packaged.IsRequired, "isRequired");
        AddIf(differences, !JsonNode.DeepEquals(current.RequiredWhen, packaged.RequiredWhen), "requiredWhen");
        AddIf(differences, !(current.Options ?? []).SequenceEqual(packaged.Options ?? [], StringComparer.Ordinal), "options");
        AddIf(differences, current.ReferenceTypeKey != packaged.ReferenceTypeKey, "referenceTypeKey");
        AddIf(differences, current.MaxLength != packaged.MaxLength, "maxLength");
        AddIf(differences, current.IsIndexed != packaged.IsIndexed, "isIndexed");
        AddIf(differences, current.SortOrder != packaged.SortOrder, "sortOrder");
        AddIf(differences, current.ListKey != packaged.ListKey, "listKey");
        return differences;
    }

    private static List<string> RuleDifferences(AddRuleRequest current, AddRuleRequest packaged)
    {
        var differences = new List<string>();
        AddIf(differences, current.Kind != packaged.Kind, "kind");
        AddIf(differences, !JsonNode.DeepEquals(current.Condition, packaged.Condition), "condition");
        AddIf(differences, !SameText(current.Message, packaged.Message), "message");
        AddIf(differences, current.FieldKey != packaged.FieldKey, "fieldKey");
        AddIf(differences, current.Priority != packaged.Priority, "priority");
        AddIf(differences, current.IsDisabled != packaged.IsDisabled, "isDisabled");
        AddIf(differences, !JsonNode.DeepEquals(current.Value, packaged.Value), "value");
        AddIf(differences, !JsonNode.DeepEquals(current.Assignments, packaged.Assignments), "assignments");
        AddIf(differences, !(current.AllowedOptions ?? []).SequenceEqual(packaged.AllowedOptions ?? [], StringComparer.Ordinal), "allowedOptions");
        return differences;
    }

    private static bool SameTransitions(IReadOnlyDictionary<string, IReadOnlyList<string>> current, IReadOnlyDictionary<string, IReadOnlyList<string>>? packaged)
    {
        // A status without targets is final either way, whether it is listed with none or left out.
        static Dictionary<string, HashSet<string>> Normalize(IReadOnlyDictionary<string, IReadOnlyList<string>>? transitions) =>
            (transitions ?? new Dictionary<string, IReadOnlyList<string>>())
                .Where(t => t.Value is { Count: > 0 })
                .ToDictionary(t => t.Key, t => t.Value.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);

        var a = Normalize(current);
        var b = Normalize(packaged);
        return a.Count == b.Count && a.All(t => b.TryGetValue(t.Key, out var targets) && targets.SetEquals(t.Value));
    }

    /// <summary>Everything about a value but its label; a value the package doesn't order keeps its place.</summary>
    private static bool SameAttributes(ValueListItem current, ValueListItemRequest packaged) =>
        (packaged.SortOrder is null || current.SortOrder == packaged.SortOrder)
        && current.IsActive == packaged.IsActive
        && current.StateCategory == packaged.StateCategory
        && current.ParentKey == packaged.ParentKey;

    /// <summary>A package that says nothing about translations, such as one from before there were any, leaves them as they are.</summary>
    private static bool ChangesTranslations(JsonObject? current, IReadOnlyDictionary<string, string>? packaged) =>
        packaged is not null && !JsonNode.DeepEquals(current, Translations.ToStored(packaged));

    private static bool SameText(string? current, string? packaged) =>
        string.Equals(Blank(current), Blank(packaged), StringComparison.Ordinal);

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void AddIf(List<string> differences, bool differs, string name)
    {
        if (differs)
        {
            differences.Add(name);
        }
    }

    private static PackageItemResult Compared(string kind, string key, List<string> differences) =>
        differences.Count == 0
            ? Result(kind, key, PackageOutcome.Unchanged)
            : Result(kind, key, PackageOutcome.Conflict, $"Differs from this environment's: {string.Join(", ", differences)}.");

    private static PackageItemResult Changed(string kind, string key, IEnumerable<string> changes) =>
        Result(kind, key, PackageOutcome.Updated, $"Changes: {string.Join(", ", changes)}.");

    private static PackageItemResult Failed(string kind, string key, MetadataError error) =>
        new(kind, key, error.Kind == MetadataErrorKind.Conflict ? PackageOutcome.Conflict : PackageOutcome.Invalid,
            [.. error.Errors.SelectMany(e => e.Value.Select(m => e.Key.Length == 0 ? m : $"{e.Key}: {m}"))]);

    private static PackageItemResult Result(string kind, string key, PackageOutcome outcome, params string[] messages) => new(kind, key, outcome, messages);

    private static CreateValueListRequest ToRequest(ValueList list) => new(
        list.Key,
        list.Name,
        list.Description,
        [.. list.Items.OrderBy(i => i.SortOrder).ThenBy(i => i.Key, StringComparer.Ordinal)
            .Select(i => new ValueListItemRequest(i.Key, i.Label, i.SortOrder, i.IsActive, i.StateCategory, i.ParentKey, Translations.OfValue(i.Translations)))]);

    private static AddFieldRequest ToRequest(FieldDefinition f) => new(
        f.Key, f.Label, f.FieldType, f.Description, f.IsRequired, (JsonObject?)f.RequiredWhen?.DeepClone(),
        f.Options.Count == 0 ? null : [.. f.Options], f.ReferenceTypeKey, f.MaxLength, f.IsIndexed, f.SortOrder, f.ListKey, Translations.OfField(f.Translations));

    private static AddRuleRequest ToRequest(RuleDefinition r) => new(
        r.RuleKey, (JsonObject?)r.Condition?.DeepClone(), r.Message, r.FieldKey, r.Priority, r.IsDisabled, r.Kind,
        r.Value?.DeepClone(), (JsonObject?)r.Assignments?.DeepClone(), r.AllowedOptions.Count == 0 ? null : [.. r.AllowedOptions]);

    private static SetLifecycleRequest ToRequest(LifecycleSnapshot l) => new(
        l.Statuses.Key,
        l.InitialStatus,
        l.Transitions.OrderBy(t => t.Key, StringComparer.Ordinal).ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal));

    private async Task<PackageState> LoadAsync(bool tracked, CancellationToken cancellationToken)
    {
        IQueryable<T> Query<T>(IQueryable<T> source)
            where T : class => tracked ? source : source.AsNoTracking();

        return new PackageState(
            await Query(db.Types).ToListAsync(cancellationToken),
            await Query(db.Fields).ToListAsync(cancellationToken),
            await Query(db.Rules).ToListAsync(cancellationToken),
            await Query(db.ValueLists.Include(l => l.Items)).ToListAsync(cancellationToken),
            await Query(db.Lifecycles).ToListAsync(cancellationToken));
    }

    /// <summary>The metadata as it will be once the entries checked so far are saved.</summary>
    private sealed record PackageState(
        List<TypeDefinition> Types,
        List<FieldDefinition> Fields,
        List<RuleDefinition> Rules,
        List<ValueList> Lists,
        List<LifecycleDefinition> Lifecycles)
    {
        public TypeHierarchy Hierarchy() => new(Types, Fields, Rules, Lists, Lifecycles);
    }

    [LoggerMessage(EventId = 3230, Level = LogLevel.Information, Message = "Exported a metadata package with {Lists} value lists and {Types} types")]
    private static partial void LogExported(ILogger logger, int lists, int types);

    [LoggerMessage(EventId = 3233, Level = LogLevel.Warning, Message = "Metadata package import lost a race with another change")]
    private static partial void LogImportRaced(ILogger logger, Exception exception);
}
