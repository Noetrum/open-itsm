namespace Noetrum.Modules.ServiceDesk.Contracts;

/// <param name="ReadsInternal">Whether they may read the item's internal notes and files.</param>
public sealed record WatcherSnapshot(Guid PersonId, bool ReadsInternal);

/// <summary>The people who follow a work item, for telling them about it.</summary>
public interface IWorkItemWatchers
{
    /// <summary>
    /// Those who may read the item now. Following an item gives no access to it, so someone who has lost access since
    /// is left out until they have it again.
    /// </summary>
    Task<IReadOnlyList<WatcherSnapshot>> GetReadersAsync(Guid workItemId, CancellationToken cancellationToken);
}
