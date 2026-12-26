using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Knowledge.Domain;

/// <summary>An article that helps with a work item, such as the one that resolved an incident.</summary>
public sealed class ArticleWorkItemLink(Guid id, Guid articleId, Guid workItemId, Guid createdById, DateTimeOffset createdAt)
{
    public Guid Id { get; private init; } = id;

    public Guid ArticleId { get; private init; } = articleId;

    public Guid WorkItemId { get; private init; } = workItemId;

    public Guid CreatedById { get; private init; } = createdById;

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; } = createdAt;
}
