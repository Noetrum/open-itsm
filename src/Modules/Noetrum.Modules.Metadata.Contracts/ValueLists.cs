namespace Noetrum.Modules.Metadata.Contracts;

/// <summary>
/// Value lists other modules rely on by key, outside type fields. Like lists behind built-in fields, administrators
/// edit their values but can't rename or delete them.
/// </summary>
public static class ReservedLists
{
    /// <summary>Categories of knowledge articles.</summary>
    public const string KnowledgeCategory = "knowledge_category";

    /// <summary>Categories the service catalog groups its items by.</summary>
    public const string CatalogCategory = "catalog_category";

    private static readonly Dictionary<string, string> Users = new(StringComparer.Ordinal)
    {
        [KnowledgeCategory] = "knowledge article categories",
        [CatalogCategory] = "service catalog categories",
    };

    /// <summary>What relies on the list, or nothing when it isn't reserved.</summary>
    public static IEnumerable<string> UsedBy(string listKey) => Users.TryGetValue(listKey, out var user) ? [user] : [];
}

/// <summary>One value of a list.</summary>
public sealed record ListValueInfo(string Key, string Label, bool IsActive);

/// <summary>Reads value lists, for modules that store list keys.</summary>
public interface IValueListReader
{
    /// <summary>The list's values in order, inactive ones included, or <c>null</c> if there's no such list.</summary>
    Task<IReadOnlyList<ListValueInfo>?> GetValuesAsync(string listKey, CancellationToken cancellationToken);
}

/// <summary>Built-in value keys other modules use by default.</summary>
public static class ResolutionCodes
{
    /// <summary>Incident resolution code for incidents a monitoring alert resolved when it cleared.</summary>
    public const string AlertCleared = "alert_cleared";
}
