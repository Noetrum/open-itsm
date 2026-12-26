namespace Noetrum.Modules.ServiceDesk.Contracts;

/// <summary>
/// Row-level read access for the current caller, for modules that show data of their own about a work item (such
/// as SLA timers). Denies by default: unknown items and items outside the caller's <c>workitems.read</c> scope are
/// both false, so callers can answer 404 without revealing whether the item exists.
/// </summary>
public interface IWorkItemVisibility
{
    Task<bool> CanReadAsync(Guid workItemId, CancellationToken cancellationToken);

    /// <summary>Whether the caller may edit the item (within their <c>workitems.update</c> scope).</summary>
    Task<bool> CanUpdateAsync(Guid workItemId, CancellationToken cancellationToken);

    /// <summary>The items among <paramref name="workItemIds"/> the caller may read; the others are left out.</summary>
    Task<IReadOnlyList<WorkItemSummary>> GetReadableAsync(IReadOnlyCollection<Guid> workItemIds, CancellationToken cancellationToken);
}

/// <summary>Enough of a work item to list it next to another module's data.</summary>
/// <param name="StateCategory"><c>New</c>, <c>Open</c>, <c>Pending</c>, <c>Resolved</c> or <c>Closed</c>; may gain values.</param>
public sealed record WorkItemSummary(Guid Id, string Number, string TypeKey, string Title, string Status, string StateCategory);
