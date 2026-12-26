namespace Noetrum.Modules.ServiceDesk.Contracts;

/// <summary>
/// Row-level read access for the current caller, for modules that show data of their own about a work item (such
/// as SLA timers). Denies by default: unknown items and items outside the caller's <c>workitems.read</c> scope are
/// both false, so callers can answer 404 without revealing whether the item exists.
/// </summary>
public interface IWorkItemVisibility
{
    Task<bool> CanReadAsync(Guid workItemId, CancellationToken cancellationToken);
}
