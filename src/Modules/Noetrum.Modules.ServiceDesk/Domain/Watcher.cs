using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>Someone who follows a work item and hears about it. It gives them no access to the item.</summary>
[Audited("servicedesk.watcher")]
public sealed class Watcher(Guid id, Guid workItemId, Guid personId, Guid addedById, DateTimeOffset createdAt)
{
    public const int MaxPerItem = 50;

    public Guid Id { get; private init; } = id;

    public Guid WorkItemId { get; private init; } = workItemId;

    public Guid PersonId { get; private init; } = personId;

    /// <summary>The watcher, or whoever added them.</summary>
    public Guid AddedById { get; private init; } = addedById;

    public DateTimeOffset CreatedAt { get; private init; } = createdAt;
}
