using Noetrum.Expressions.Queries;

namespace Noetrum.Modules.Metadata.Contracts;

/// <summary>The fields administrators define or that belong to certain types, for searching records by field name.</summary>
public interface ISearchFieldCatalog
{
    /// <summary>
    /// The type, the status (for families with lifecycles), and every built-in and extension field of any type in the family.
    /// Retired choices are included, since older records still hold them.
    /// </summary>
    Task<IReadOnlyList<SearchField>> ListAsync(BaseFamily family, CancellationToken cancellationToken);
}

public static class SearchFieldLists
{
    private const string ExtensionPrefix = "ext.";

    /// <summary>
    /// The fields a search can use: those every record has (<paramref name="common"/>) and those of the catalog. An administrator's
    /// field can't take over the name of one that every record has, but its <c>ext.</c> name always works.
    /// </summary>
    /// <param name="mayReadPeople">
    /// Whether the caller may look people and groups up. Without that, custom person and group fields show only an id, so they can't be
    /// searched by name.
    /// </param>
    public static IReadOnlyList<SearchField> With(this IReadOnlyList<SearchField> common, IReadOnlyList<SearchField> catalog, bool mayReadPeople)
    {
        ArgumentNullException.ThrowIfNull(common);
        ArgumentNullException.ThrowIfNull(catalog);
        var everywhere = catalog.Where(f => f.Path is "typeKey" or "status").ToList();
        var reserved = common.Concat(everywhere).SelectMany(f => f.Names).Select(SearchText.Normalize).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. common,
            .. everywhere,
            .. catalog.Except(everywhere).Select(f => f with
            {
                Names = [.. f.Names.Where(n => !reserved.Contains(SearchText.Normalize(n)))],
                HidesNames = !mayReadPeople && f.Kind is SearchFieldKind.Person or SearchFieldKind.Group && f.Path.StartsWith(ExtensionPrefix, StringComparison.Ordinal),
            }),
        ];
    }
}
