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
    /// Writers edit drafts; changing what readers already see (published or retired articles) takes <c>kb.publish</c>.
    /// </summary>
    public static string? CannotEdit(Article article, EffectivePermissions permissions) =>
        article.Status == ArticleStatus.Draft
            ? permissions.Has(CorePermissions.KnowledgeDraft) || permissions.Has(CorePermissions.KnowledgePublish) ? null : "Writing articles needs kb.draft."
            : permissions.Has(CorePermissions.KnowledgePublish) ? null : "Only knowledge managers (kb.publish) can change a published or retired article.";
}
