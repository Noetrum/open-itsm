namespace Noetrum.Modules.ServiceDesk.Contracts;

/// <summary>Satisfaction surveys of resolved work items, for asking people to answer them.</summary>
public interface IWorkItemSurveys
{
    /// <summary>Whether the item's requester can rate it now and hasn't yet.</summary>
    Task<bool> IsWaitingAsync(Guid workItemId, CancellationToken cancellationToken);
}
