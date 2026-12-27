namespace Noetrum.Modules.Metadata.Contracts;

/// <summary>
/// Reports what in another module uses a value list by key. A list in use can't be renamed or deleted, so modules that
/// store list keys register an implementation.
/// </summary>
public interface IValueListUsage
{
    /// <summary>What uses the list, in words, such as "catalog item new_laptop"; empty when nothing does.</summary>
    Task<IReadOnlyList<string>> GetUsagesAsync(string listKey, CancellationToken cancellationToken);
}
