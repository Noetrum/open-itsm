using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Knowledge.Data;
using Noetrum.Modules.Knowledge.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.Knowledge.Application;

/// <summary>
/// Articles that help with work items. Endpoints require <c>kb.read</c>, and each side keeps its own access rules:
/// ServiceDesk decides about the work item (reading links needs read access to it, changing them needs
/// <c>workitems.update</c> on it), and only articles the caller may read are listed or linked. What the caller
/// can't reach is reported as not found, so its existence isn't revealed.
/// </summary>
public sealed partial class ArticleLinkService(
    KnowledgeDbContext db,
    IWorkItemVisibility workItems,
    ICurrentCaller caller,
    ICurrentPerson currentPerson,
    TimeProvider timeProvider,
    ILogger<ArticleLinkService> logger)
{
    public const int MaxLinksPerWorkItem = 20;

    /// <summary>The articles linked to the work item that the caller may read; null when the caller can't read the work item.</summary>
    public async Task<IReadOnlyList<ArticleSummaryDto>?> ListForWorkItemAsync(Guid workItemId, CancellationToken cancellationToken)
    {
        if (!await workItems.CanReadAsync(workItemId, cancellationToken))
        {
            return null;
        }

        var permissions = (await caller.GetAsync(cancellationToken)).Permissions;
        var linked = db.WorkItemLinks.AsNoTracking().Where(l => l.WorkItemId == workItemId).Select(l => l.ArticleId);
        var rows = await ArticleAccess.Visible(db.Articles.AsNoTracking(), permissions)
            .Where(a => linked.Contains(a.Id))
            .OrderBy(a => a.Title)
            .Take(MaxLinksPerWorkItem)
            .Select(ArticleService.Summary)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => r.ToDto())];
    }

    /// <summary>Work items linked to the article, among those the caller may read; null when the caller can't read the article.</summary>
    public async Task<IReadOnlyList<ArticleWorkItemDto>?> ListForArticleAsync(Guid articleId, CancellationToken cancellationToken)
    {
        if (!await IsVisibleAsync(articleId, cancellationToken))
        {
            return null;
        }

        // Bounded: an article that helped with thousands of tickets shows the most recent links.
        var ids = await db.WorkItemLinks.AsNoTracking()
            .Where(l => l.ArticleId == articleId)
            .OrderByDescending(l => l.Id)
            .Take(500)
            .Select(l => l.WorkItemId)
            .ToListAsync(cancellationToken);
        var readable = await workItems.GetReadableAsync(ids, cancellationToken);
        return [.. readable.Select(w => new ArticleWorkItemDto(w.Id, w.Number, w.TypeKey, w.Title, w.Status, w.StateCategory))];
    }

    public async Task<KnowledgeResult<ArticleSummaryDto>> LinkAsync(Guid workItemId, Guid articleId, CancellationToken cancellationToken)
    {
        if (!await workItems.CanUpdateAsync(workItemId, cancellationToken))
        {
            return KnowledgeError.WorkItemNotFound;
        }

        var permissions = (await caller.GetAsync(cancellationToken)).Permissions;
        var row = await ArticleAccess.Visible(db.Articles.AsNoTracking(), permissions)
            .Where(a => a.Id == articleId)
            .Select(ArticleService.Summary)
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return KnowledgeError.NotFound;
        }

        if (await db.WorkItemLinks.AnyAsync(l => l.WorkItemId == workItemId && l.ArticleId == articleId, cancellationToken))
        {
            return row.ToDto();
        }

        if (row.Status == ArticleStatus.Retired)
        {
            return KnowledgeError.Conflict("Retired articles can't be linked to work items.");
        }

        if (await db.WorkItemLinks.CountAsync(l => l.WorkItemId == workItemId, cancellationToken) >= MaxLinksPerWorkItem)
        {
            return KnowledgeError.Conflict($"A work item can be linked to at most {MaxLinksPerWorkItem} articles. Remove some first.");
        }

        if (await currentPerson.GetAsync(cancellationToken) is not { } person)
        {
            return KnowledgeError.Forbidden("The caller has no person record.");
        }

        var now = timeProvider.GetUtcNow();
        db.WorkItemLinks.Add(new ArticleWorkItemLink(OrderedIds.Next(now), articleId, workItemId, person.Id, now));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Linked concurrently: the outcome is the same.
            db.ChangeTracker.Clear();
        }

        LogLinked(logger, workItemId, articleId);
        return row.ToDto();
    }

    /// <summary>
    /// Removes the link. False when the caller can't edit the work item or read the article; true when there was no link.
    /// </summary>
    public async Task<bool> UnlinkAsync(Guid workItemId, Guid articleId, CancellationToken cancellationToken)
    {
        if (!await workItems.CanUpdateAsync(workItemId, cancellationToken) || !await IsVisibleAsync(articleId, cancellationToken))
        {
            return false;
        }

        if (await db.WorkItemLinks.SingleOrDefaultAsync(l => l.WorkItemId == workItemId && l.ArticleId == articleId, cancellationToken) is { } link)
        {
            db.WorkItemLinks.Remove(link);
            await db.SaveChangesAsync(cancellationToken);
            LogUnlinked(logger, workItemId, articleId);
        }

        return true;
    }

    private async Task<bool> IsVisibleAsync(Guid articleId, CancellationToken cancellationToken)
    {
        var permissions = (await caller.GetAsync(cancellationToken)).Permissions;
        return await ArticleAccess.Visible(db.Articles.AsNoTracking(), permissions).AnyAsync(a => a.Id == articleId, cancellationToken);
    }

    [LoggerMessage(EventId = 10020, Level = LogLevel.Information, Message = "Linked knowledge article {ArticleId} to work item {WorkItemId}")]
    private static partial void LogLinked(ILogger logger, Guid workItemId, Guid articleId);

    [LoggerMessage(EventId = 10021, Level = LogLevel.Information, Message = "Unlinked knowledge article {ArticleId} from work item {WorkItemId}")]
    private static partial void LogUnlinked(ILogger logger, Guid workItemId, Guid articleId);
}
