using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Noetrum.Modules.Automation.Application;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.Sla.Application;
using Noetrum.Persistence;

namespace Noetrum.Host.ConfigurationPackages;

/// <summary>Why a module refused an entry.</summary>
/// <param name="IsConflict">It clashes with what is there, rather than being invalid in itself.</param>
internal sealed record PackageFailure(bool IsConflict, IReadOnlyList<string> Messages)
{
    public static PackageFailure Gone { get; } = new(IsConflict: true, ["It was deleted while the package was being imported. Try again."]);

    public static PackageFailure? From(SlaError? error) =>
        error is null ? null : From(error.Kind is SlaErrorKind.Conflict or SlaErrorKind.PreconditionFailed, error.Errors);

    public static PackageFailure? From(AutomationError? error) =>
        error is null ? null : From(error.Kind is AutomationErrorKind.Conflict or AutomationErrorKind.PreconditionFailed, error.Errors);

    public static PackageFailure? From(CmdbError? error) =>
        error is null ? null : From(error.Kind is CmdbErrorKind.Conflict or CmdbErrorKind.PreconditionFailed, error.Errors);

    public static PackageFailure? From(WorkItemError? error) =>
        error is null ? null : From(error.Kind is WorkItemErrorKind.Conflict or WorkItemErrorKind.PreconditionFailed, error.Errors);

    private static PackageFailure From(bool isConflict, IReadOnlyDictionary<string, string[]> errors) =>
        new(isConflict, [.. errors.SelectMany(e => e.Value.Select(m => e.Key.Length == 0 ? m : $"{e.Key}: {m}"))]);
}

/// <summary>How to read and save one kind of entry through its module's service.</summary>
/// <param name="Load">Everything stored, by key.</param>
/// <param name="Get">The stored entry, or null.</param>
internal sealed record PackageSection<TRequest>(
    string Kind,
    Func<CancellationToken, Task<Dictionary<string, TRequest>>> Load,
    Func<TRequest, CancellationToken, Task<PackageFailure?>> Create,
    Func<TRequest, CancellationToken, Task<PackageFailure?>> Update,
    Func<string, CancellationToken, Task<TRequest?>> Get)
    where TRequest : class;

/// <summary>Adds a package's entries to the open transaction and reports what happened to each.</summary>
internal sealed class PackageImporter(SharedTransaction transaction, List<PackageItemResult> results, bool update)
{
    private const string Savepoint = "package_entry";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task ImportAsync<TRequest>(PackageSection<TRequest> section, IReadOnlyList<PackageEntry<TRequest>> entries, CancellationToken cancellationToken)
        where TRequest : class
    {
        var stored = await section.Load(cancellationToken);
        foreach (var entry in entries)
        {
            var (outcome, messages) = stored.TryGetValue(entry.Key, out var existing)
                ? await UpdateAsync(section, entry, existing, cancellationToken)
                : await CreateAsync(section, entry, cancellationToken);
            results.Add(new PackageItemResult(section.Kind, entry.Key, outcome, messages));
        }
    }

    private async Task<(PackageOutcome Outcome, IReadOnlyList<string> Messages)> CreateAsync<TRequest>(
        PackageSection<TRequest> section, PackageEntry<TRequest> entry, CancellationToken cancellationToken)
        where TRequest : class
    {
        if (entry.Problems.Count > 0)
        {
            return (PackageOutcome.Invalid, entry.Problems);
        }

        var failure = await section.Create(entry.Request, cancellationToken);

        // A row that failed to save would be tried again with the next entry.
        transaction.ClearTracked();
        return failure is null ? (PackageOutcome.Created, []) : Refused(failure);
    }

    /// <summary>
    /// Saves the packaged entry over the stored one and compares the two as stored, so a package that only writes the same
    /// thing differently (untrimmed text, an empty list instead of none) counts as unchanged. That, and a difference
    /// this mode doesn't import, is undone at once.
    /// </summary>
    private async Task<(PackageOutcome Outcome, IReadOnlyList<string> Messages)> UpdateAsync<TRequest>(
        PackageSection<TRequest> section, PackageEntry<TRequest> entry, TRequest existing, CancellationToken cancellationToken)
        where TRequest : class
    {
        var differences = Differences(existing, entry.Request);
        if (differences.Count == 0)
        {
            return (PackageOutcome.Unchanged, []);
        }

        if (entry.Problems.Count > 0)
        {
            return (PackageOutcome.Invalid, entry.Problems);
        }

        await transaction.CreateSavepointAsync(Savepoint, cancellationToken);
        var failure = await section.Update(entry.Request, cancellationToken);
        if (failure is null)
        {
            var saved = await section.Get(entry.Key, cancellationToken);
            differences = saved is null ? differences : Differences(existing, saved);
            if (update && differences.Count > 0)
            {
                transaction.ClearTracked();
                return (PackageOutcome.Updated, [$"Changes: {string.Join(", ", differences)}."]);
            }
        }

        await transaction.RollbackToSavepointAsync(Savepoint, cancellationToken);
        if (differences.Count == 0)
        {
            return (PackageOutcome.Unchanged, []);
        }

        return failure is not null && update
            ? Refused(failure)
            : (PackageOutcome.Conflict, [$"Differs from this environment's: {string.Join(", ", differences)}."]);
    }

    private static (PackageOutcome Outcome, IReadOnlyList<string> Messages) Refused(PackageFailure failure) =>
        (failure.IsConflict ? PackageOutcome.Conflict : PackageOutcome.Invalid, failure.Messages);

    /// <summary>The names of the properties that differ. Catalog requests nest theirs under <c>item</c>.</summary>
    internal static IReadOnlyList<string> Differences<TRequest>(TRequest current, TRequest packaged)
        where TRequest : class
    {
        var a = Flatten(current);
        var b = Flatten(packaged);
        return [.. a.Select(p => p.Key).Union(b.Select(p => p.Key), StringComparer.Ordinal).Where(key => !JsonNode.DeepEquals(a[key], b[key]))];
    }

    private static bool IsBlank(JsonNode? value) => value switch
    {
        JsonArray items => items.Count == 0,
        JsonValue text => text.GetValueKind() == JsonValueKind.String && string.IsNullOrWhiteSpace(text.GetValue<string>()),
        _ => value is null,
    };

    private static JsonObject Flatten<TRequest>(TRequest request)
        where TRequest : class
    {
        var json = JsonSerializer.SerializeToNode(request, Json)!.AsObject();
        var properties = request is CreateCatalogItemRequest ? json["item"]!.AsObject() : json;

        // Modules differ in whether they store blank text and empty lists as such or as nothing.
        foreach (var (key, _) in properties.Where(p => IsBlank(p.Value)).ToList())
        {
            properties.Remove(key);
        }

        return properties;
    }
}
