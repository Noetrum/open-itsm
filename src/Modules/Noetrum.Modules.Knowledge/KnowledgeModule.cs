using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Modules.Knowledge.Api;
using Noetrum.Modules.Knowledge.Application;
using Noetrum.Modules.Knowledge.Data;
using Noetrum.Persistence;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.Knowledge;

/// <summary>Knowledge articles: drafts written by staff, published to staff or to everyone, and retired.</summary>
public static class KnowledgeModule
{
    public static IServiceCollection AddKnowledgeModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<KnowledgeDbContext>(configuration, KnowledgeDbContext.SchemaName, migrationOrder: 90);
        services.TryAddScoped<ArticleService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISampleDataLoader, KnowledgeSampleData>());
        services.TryAddScoped<ArticleLinkService>();
        return services;
    }

    public static IEndpointRouteBuilder MapKnowledgeEndpoints(this IEndpointRouteBuilder api)
    {
        var articles = api.MapGroup("/knowledge/articles").WithTags("Knowledge");

        articles.MapGet("/", KnowledgeEndpoints.List)
            .WithName("ListKnowledgeArticles")
            .WithSummary("Articles the caller may read, newest first; with q, the best matches by relevance (not paged).")
            .RequirePermission(CorePermissions.KnowledgeRead);

        articles.MapGet("/{id:guid}", KnowledgeEndpoints.Get)
            .WithName("GetKnowledgeArticle")
            .WithSummary("An article with its ETag. Readers see published Public articles; writers (kb.draft) see all.")
            .RequirePermission(CorePermissions.KnowledgeRead);

        articles.MapPost("/", KnowledgeEndpoints.Create)
            .WithName("CreateKnowledgeArticle")
            .WithSummary("Write a draft article. The audience defaults to Internal.")
            .RequirePermission(CorePermissions.KnowledgeDraft);

        articles.MapPut("/{id:guid}", KnowledgeEndpoints.Update)
            .WithName("UpdateKnowledgeArticle")
            .WithSummary("Replace a draft's or retired article's text and audience. Requires If-Match. Drafts: author or kb.publish; in review or retired: kb.publish. Published articles change through revisions (409).")
            .RequirePermission(CorePermissions.KnowledgeDraft);

        articles.MapPost("/{id:guid}/publish", KnowledgeEndpoints.Publish)
            .WithName("PublishKnowledgeArticle")
            .WithSummary("Publish a draft (in review or not), or restore a retired article. Records a published revision. Requires If-Match.")
            .RequirePermission(CorePermissions.KnowledgePublish);

        articles.MapPost("/{id:guid}/retire", KnowledgeEndpoints.Retire)
            .WithName("RetireKnowledgeArticle")
            .WithSummary("Retire a published article: readers no longer see it. Requires If-Match.")
            .RequirePermission(CorePermissions.KnowledgePublish);

        articles.MapPost("/{id:guid}/submit", KnowledgeEndpoints.Submit)
            .WithName("SubmitKnowledgeArticle")
            .WithSummary("Send a draft for review. Its author or a knowledge manager can. Requires If-Match.")
            .RequirePermission(CorePermissions.KnowledgeDraft);

        articles.MapPost("/{id:guid}/return", KnowledgeEndpoints.ReturnToDraft)
            .WithName("ReturnKnowledgeArticleToDraft")
            .WithSummary("Return an article in review to draft. Requires If-Match.")
            .RequirePermission(CorePermissions.KnowledgePublish);

        articles.MapGet("/{id:guid}/work-items", KnowledgeEndpoints.ListWorkItems)
            .WithName("ListKnowledgeArticleWorkItems")
            .WithSummary("Work items the article is linked to, among those the caller may read.")
            .RequirePermission(CorePermissions.KnowledgeRead);

        articles.MapGet("/{id:guid}/revisions", KnowledgeEndpoints.ListRevisions)
            .WithName("ListKnowledgeArticleRevisions")
            .WithSummary("The article's revisions, newest first: open changes (Draft, InReview) and its published history.")
            .RequirePermission(CorePermissions.KnowledgeDraft);

        articles.MapPost("/{id:guid}/revisions", KnowledgeEndpoints.StartRevision)
            .WithName("StartKnowledgeArticleRevision")
            .WithSummary("Start changing a published article: a draft revision copied from the live text. One open revision per article.")
            .RequirePermission(CorePermissions.KnowledgeDraft);

        articles.MapGet("/{id:guid}/revisions/{revisionId:guid}", KnowledgeEndpoints.GetRevision)
            .WithName("GetKnowledgeArticleRevision")
            .WithSummary("A revision with its text and ETag.")
            .RequirePermission(CorePermissions.KnowledgeDraft);

        articles.MapPut("/{id:guid}/revisions/{revisionId:guid}", KnowledgeEndpoints.UpdateRevision)
            .WithName("UpdateKnowledgeArticleRevision")
            .WithSummary("Replace an open revision's text and audience. Drafts: author or kb.publish; in review: kb.publish. Requires If-Match.")
            .RequirePermission(CorePermissions.KnowledgeDraft);

        articles.MapPost("/{id:guid}/revisions/{revisionId:guid}/submit", KnowledgeEndpoints.SubmitRevision)
            .WithName("SubmitKnowledgeArticleRevision")
            .WithSummary("Send a draft revision for review. Requires If-Match.")
            .RequirePermission(CorePermissions.KnowledgeDraft);

        articles.MapPost("/{id:guid}/revisions/{revisionId:guid}/return", KnowledgeEndpoints.ReturnRevision)
            .WithName("ReturnKnowledgeArticleRevision")
            .WithSummary("Return a revision in review to draft. Requires If-Match.")
            .RequirePermission(CorePermissions.KnowledgePublish);

        articles.MapPost("/{id:guid}/revisions/{revisionId:guid}/publish", KnowledgeEndpoints.PublishRevision)
            .WithName("PublishKnowledgeArticleRevision")
            .WithSummary("Put an open revision live. Returns the article. Requires the revision's If-Match.")
            .RequirePermission(CorePermissions.KnowledgePublish);

        articles.MapDelete("/{id:guid}/revisions/{revisionId:guid}", KnowledgeEndpoints.DiscardRevision)
            .WithName("DiscardKnowledgeArticleRevision")
            .WithSummary("Discard an open revision. Requires If-Match.")
            .RequirePermission(CorePermissions.KnowledgeDraft);

        articles.MapDelete("/{id:guid}", KnowledgeEndpoints.Delete)
            .WithName("DeleteKnowledgeArticle")
            .WithSummary("Delete a draft that was never published. Requires If-Match.")
            .RequirePermission(CorePermissions.KnowledgeDraft);

        // ServiceDesk decides about the work item itself: reading needs read access, linking needs workitems.update.
        var workItem = api.MapGroup("/work-items/{id:guid}/articles").WithTags("Knowledge").RequirePermission(CorePermissions.KnowledgeRead);

        workItem.MapGet("/", KnowledgeEndpoints.ListForWorkItem)
            .WithName("ListWorkItemArticles")
            .WithSummary("Knowledge articles linked to the work item, among those the caller may read.");

        workItem.MapPut("/{articleId:guid}", KnowledgeEndpoints.Link)
            .WithName("LinkWorkItemArticle")
            .WithSummary("Link a knowledge article to the work item. Needs workitems.update on the work item. Linking twice is fine; retired articles can't be linked.");

        workItem.MapDelete("/{articleId:guid}", KnowledgeEndpoints.Unlink)
            .WithName("UnlinkWorkItemArticle")
            .WithSummary("Remove a knowledge article from the work item. Needs workitems.update on the work item.");

        return api;
    }
}
