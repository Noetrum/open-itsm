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

public enum PackageOutcome
{
    /// <summary>The target doesn't have it; importing adds it.</summary>
    Created,

    /// <summary>A value list the target has, gaining values or new labels. Nothing else about its values changes.</summary>
    Updated,

    /// <summary>The target already has it exactly as packaged.</summary>
    Unchanged,

    /// <summary>The target has it with a different definition. Imports never overwrite these.</summary>
    Conflict,

    /// <summary>It fails the checks an API call to create it would.</summary>
    Invalid,
}

/// <param name="Kind"><c>valueList</c>, <c>type</c>, <c>field</c>, <c>rule</c>, <c>lifecycle</c> or <c>package</c>.</param>
/// <param name="Key">The list or type key; for fields and rules, <c>type.key</c>.</param>
/// <param name="Messages">Why it conflicts or is invalid.</param>
public sealed record PackageItemResult(string Kind, string Key, PackageOutcome Outcome, IReadOnlyList<string> Messages);

/// <param name="Applied">Whether the changes were saved: never for a dry run, and only when nothing conflicts or is invalid.</param>
public sealed record MetadataImportResult(bool Applied, bool DryRun, IReadOnlyList<PackageItemResult> Items);
