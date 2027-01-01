using Microsoft.EntityFrameworkCore;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

public sealed partial class WorkItemService
{
    /// <summary>Those of the items the caller can read, in no particular order.</summary>
    internal async Task<IReadOnlyList<WorkItemDto>> GetReadableDtosAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        return await ToDtosAsync(
            await db.WorkItems.AsNoTracking().Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead)).Where(w => ids.Contains(w.Id)).ToListAsync(cancellationToken), cancellationToken);
    }
}
