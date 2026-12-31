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
