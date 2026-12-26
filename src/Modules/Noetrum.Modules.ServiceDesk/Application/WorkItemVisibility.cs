using Noetrum.Modules.ServiceDesk.Contracts;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>The current caller's read access to work items, for other modules (see <see cref="IWorkItemVisibility"/>).</summary>
internal sealed class WorkItemVisibility(WorkItemService service) : IWorkItemVisibility
{
    public Task<bool> CanReadAsync(Guid workItemId, CancellationToken cancellationToken) => service.CanReadAsync(workItemId, cancellationToken);
}
