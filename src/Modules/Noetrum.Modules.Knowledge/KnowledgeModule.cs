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

namespace Noetrum.Modules.Knowledge;

/// <summary>Knowledge articles: drafts written by staff, published to staff or to everyone, and retired.</summary>
public static class KnowledgeModule
{
    public static IServiceCollection AddKnowledgeModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<KnowledgeDbContext>(configuration, KnowledgeDbContext.SchemaName, migrationOrder: 90);
        services.TryAddScoped<ArticleService>();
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
            .WithSummary("Replace an article's text and audience. Requires If-Match. Published and retired articles need kb.publish.")
            .RequirePermission(CorePermissions.KnowledgeDraft);

        articles.MapPost("/{id:guid}/publish", KnowledgeEndpoints.Publish)
            .WithName("PublishKnowledgeArticle")
            .WithSummary("Publish a draft, or restore a retired article. Requires If-Match.")
            .RequirePermission(CorePermissions.KnowledgePublish);

        articles.MapPost("/{id:guid}/retire", KnowledgeEndpoints.Retire)
            .WithName("RetireKnowledgeArticle")
            .WithSummary("Retire a published article: readers no longer see it. Requires If-Match.")
            .RequirePermission(CorePermissions.KnowledgePublish);

        articles.MapDelete("/{id:guid}", KnowledgeEndpoints.Delete)
            .WithName("DeleteKnowledgeArticle")
            .WithSummary("Delete a draft that was never published. Requires If-Match.")
            .RequirePermission(CorePermissions.KnowledgeDraft);

        return api;
    }
}
