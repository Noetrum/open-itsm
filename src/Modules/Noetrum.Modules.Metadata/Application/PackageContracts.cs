using Noetrum.Modules.Metadata.Domain;

namespace Noetrum.Modules.Metadata.Application;

/// <summary>
/// The metadata part of a configuration package: admin-defined value lists, types and the fields, rules and
/// lifecycles declared on them (including those added to built-in types).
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
    /// Also changes what the API can change: value lists (name, description, each packaged value), types, fields, rules,
    /// lifecycles, SLAs, approval policies, catalog items, commands and automation rules. What can't change once
    /// created, such as a type's parent or what a field holds, is still a conflict. Nothing is ever deleted: entries
    /// missing from the package stay.
    /// </summary>
    Update,
}

public enum PackageOutcome
{
    /// <summary>The target doesn't have it; importing adds it.</summary>
    Created,

    /// <summary>
    /// The target has it and importing changes it: a value list gaining values or labels or, in update mode, an entry
    /// taking the package's definition.
    /// </summary>
    Updated,

    /// <summary>The target already has it exactly as packaged.</summary>
    Unchanged,

    /// <summary>The target has it with a different definition that this import mode doesn't overwrite.</summary>
    Conflict,

    /// <summary>It fails the checks an API call to create it would.</summary>
    Invalid,
}

/// <summary>What planning a metadata import found.</summary>
/// <param name="Hierarchy">The metadata as it will be once the plan is saved, without the entries that failed.</param>
public sealed record MetadataImportPlan(IReadOnlyList<PackageItemResult> Items, TypeHierarchy Hierarchy);

/// <param name="Kind">
/// <c>valueList</c>, <c>type</c>, <c>field</c>, <c>rule</c>, <c>lifecycle</c>, <c>slaCalendar</c>, <c>slaPolicy</c>,
/// <c>approvalPolicy</c>, <c>catalogItem</c>, <c>command</c>, <c>automationRule</c> or <c>package</c>.
/// </param>
/// <param name="Key">The entry's key; for fields and rules, <c>type.key</c>.</param>
/// <param name="Messages">Why it conflicts or is invalid; for an update, what changes.</param>
public sealed record PackageItemResult(string Kind, string Key, PackageOutcome Outcome, IReadOnlyList<string> Messages);

/// <param name="Applied">Whether the changes were saved: never for a dry run, and only when nothing conflicts or is invalid.</param>
public sealed record MetadataImportResult(bool Applied, bool DryRun, IReadOnlyList<PackageItemResult> Items, PackageImportMode Mode = PackageImportMode.Add);
