namespace Noetrum.Modules.Metadata.Application;

/// <summary>
/// Admin-defined metadata, exported from one environment to import into another: value lists, types and the
/// fields, rules and lifecycles declared on them (including those added to built-in types).
/// </summary>
/// <param name="FormatVersion">Always <c>1</c> for now; imports refuse versions they don't know.</param>
public sealed record MetadataPackage(int FormatVersion, IReadOnlyList<CreateValueListRequest>? ValueLists = null, IReadOnlyList<PackageType>? Types = null)
{
    public const int CurrentFormatVersion = 1;
}

/// <summary>A type and what is declared on it.</summary>
/// <param name="Name">Omitted for built-in types, which every environment has. Required for a type the target doesn't have.</param>
/// <param name="ParentKey">Omitted for built-in types. Required for a type the target doesn't have.</param>
public sealed record PackageType(
    string Key,
    string? Name = null,
    string? ParentKey = null,
    string? Description = null,
    bool IsAbstract = false,
    IReadOnlyList<AddFieldRequest>? Fields = null,
    IReadOnlyList<AddRuleRequest>? Rules = null,
    SetLifecycleRequest? Lifecycle = null);

/// <summary>How an import treats entries the target already has with a different definition.</summary>
public enum PackageImportMode
{
    /// <summary>Only adds: new entries, and new values and labels on existing lists. Other differences are conflicts.</summary>
    Add,

    /// <summary>
    /// Also changes what the API can change: value lists (name, description, each packaged value), rules and
    /// lifecycles. Types and fields can't be changed once created, so differences there are still conflicts.
    /// Nothing is ever deleted: values, rules and fields missing from the package stay.
    /// </summary>
    Update,
}

public enum PackageOutcome
{
    /// <summary>The target doesn't have it; importing adds it.</summary>
    Created,

    /// <summary>
    /// The target has it and importing changes it: a value list gaining values or labels or, in update mode, a list,
    /// rule or lifecycle taking the package's definition.
    /// </summary>
    Updated,

    /// <summary>The target already has it exactly as packaged.</summary>
    Unchanged,

    /// <summary>The target has it with a different definition that this import mode doesn't overwrite.</summary>
    Conflict,

    /// <summary>It fails the checks an API call to create it would.</summary>
    Invalid,
}

/// <param name="Kind"><c>valueList</c>, <c>type</c>, <c>field</c>, <c>rule</c>, <c>lifecycle</c> or <c>package</c>.</param>
/// <param name="Key">The list or type key; for fields and rules, <c>type.key</c>.</param>
/// <param name="Messages">Why it conflicts or is invalid; for an update, what changes.</param>
public sealed record PackageItemResult(string Kind, string Key, PackageOutcome Outcome, IReadOnlyList<string> Messages);

/// <param name="Applied">Whether the changes were saved: never for a dry run, and only when nothing conflicts or is invalid.</param>
public sealed record MetadataImportResult(bool Applied, bool DryRun, IReadOnlyList<PackageItemResult> Items, PackageImportMode Mode = PackageImportMode.Add);
