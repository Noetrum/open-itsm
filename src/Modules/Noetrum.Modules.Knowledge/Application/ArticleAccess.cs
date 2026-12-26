using Noetrum.Authorization;
using Noetrum.Modules.Knowledge.Domain;

namespace Noetrum.Modules.Knowledge.Application;

/// <summary>
/// Who sees which articles. <c>kb.read</c> alone: published Public articles. <c>kb.draft</c> (writers) also sees
/// Internal articles, drafts and retired articles. Unknown audiences or states are hidden from readers.
/// </summary>
internal static class ArticleAccess
{
    public static bool CanSeeAll(EffectivePermissions permissions) =>
        permissions.Has(CorePermissions.KnowledgeDraft) || permissions.Has(CorePermissions.KnowledgePublish);

    public static IQueryable<Article> Visible(IQueryable<Article> articles, EffectivePermissions permissions)
    {
        if (CanSeeAll(permissions))
        {
            return articles;
        }

        return permissions.Has(CorePermissions.KnowledgeRead)
            ? articles.Where(a => a.Status == ArticleStatus.Published && a.Audience == ArticleAudience.Public)
            : articles.Where(_ => false);
    }

    /// <summary>
    /// A draft belongs to its author: other writers can read it, but only the author or a knowledge manager
    /// (<c>kb.publish</c>) can change or delete it. Once submitted for review, and for retired articles, only knowledge
    /// managers can. (Published articles change through revisions; see <see cref="ArticleService"/>.)
    /// </summary>
    public static string? CannotEdit(Article article, EffectivePermissions permissions, Guid personId)
    {
        if (permissions.Has(CorePermissions.KnowledgePublish))
        {
            return null;
        }

        if (article.Status == ArticleStatus.InReview)
        {
            return "Only knowledge managers (kb.publish) can change an article in review.";
        }

        if (article.Status != ArticleStatus.Draft)
        {
            return "Only knowledge managers (kb.publish) can change a published or retired article.";
        }

        if (!permissions.Has(CorePermissions.KnowledgeDraft))
        {
            return "Writing articles needs kb.draft.";
        }

        return article.AuthorId == personId ? null : "Only the draft's author or a knowledge manager (kb.publish) can change it.";
    }
}

