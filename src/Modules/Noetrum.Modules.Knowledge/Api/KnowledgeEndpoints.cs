using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.Knowledge.Application;
using Noetrum.Modules.Knowledge.Domain;
using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.Modules.Knowledge.Api;

internal static class KnowledgeEndpoints
{
    public static async Task<Results<Ok<ArticlePage>, ValidationProblem, ProblemHttpResult>> List(
        ArticleStatus? status, ArticleAudience? audience, string? q, Guid? before, int? limit, string? category, ArticleService service, CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(new ArticleQuery(status, audience, q, before, limit, category), cancellationToken);
        return result.Value is { } page ? TypedResults.Ok(page) : ToProblem<Ok<ArticlePage>>(result.Error);
    }

    public static async Task<Results<Ok<ArticleDto>, NotFound>> Get(Guid id, ArticleService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(id, cancellationToken) is not { } article)
        {
            return TypedResults.NotFound();
        }

        response.Headers.ETag = EntityTag.Format(article.Version);
        return TypedResults.Ok(article.Article);
    }

    public static async Task<Results<Created<ArticleDto>, ValidationProblem, ProblemHttpResult>> Create(
        CreateArticleRequest request, ArticleService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Value is not { } created)
        {
            return ToProblem<Created<ArticleDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(created.Version);
        return TypedResults.Created($"/api/v1/knowledge/articles/{created.Article.Id}", created.Article);
    }

    public static async Task<Results<Ok<ArticleDto>, ValidationProblem, ProblemHttpResult>> Update(
        Guid id, UpdateArticleRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, ArticleService service, HttpResponse response, CancellationToken cancellationToken) =>
        Versioned(await service.UpdateAsync(id, request, ifMatch, cancellationToken), response);

    public static async Task<Results<Ok<ArticleDto>, ValidationProblem, ProblemHttpResult>> Publish(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, ArticleService service, HttpResponse response, CancellationToken cancellationToken) =>
        Versioned(await service.PublishAsync(id, ifMatch, cancellationToken), response);

    public static async Task<Results<Ok<ArticleDto>, ValidationProblem, ProblemHttpResult>> Retire(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, ArticleService service, HttpResponse response, CancellationToken cancellationToken) =>
        Versioned(await service.RetireAsync(id, ifMatch, cancellationToken), response);

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, ArticleService service, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(id, ifMatch, cancellationToken);
        return result.Error is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();
    }

    public static async Task<Results<Ok<ArticleDto>, ValidationProblem, ProblemHttpResult>> Submit(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, ArticleService service, HttpResponse response, CancellationToken cancellationToken) =>
        Versioned(await service.SubmitAsync(id, ifMatch, cancellationToken), response);

    public static async Task<Results<Ok<ArticleDto>, ValidationProblem, ProblemHttpResult>> ReturnToDraft(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, ArticleService service, HttpResponse response, CancellationToken cancellationToken) =>
        Versioned(await service.ReturnToDraftAsync(id, ifMatch, cancellationToken), response);

    public static async Task<Results<Ok<IReadOnlyList<ArticleRevisionSummaryDto>>, ValidationProblem, ProblemHttpResult>> ListRevisions(
        Guid id, ArticleService service, CancellationToken cancellationToken)
    {
        var result = await service.ListRevisionsAsync(id, cancellationToken);
        return result.Value is { } list ? TypedResults.Ok(list) : ToProblem<Ok<IReadOnlyList<ArticleRevisionSummaryDto>>>(result.Error);
    }

    public static async Task<Results<Ok<ArticleRevisionDto>, ValidationProblem, ProblemHttpResult>> GetRevision(
        Guid id, Guid revisionId, ArticleService service, HttpResponse response, CancellationToken cancellationToken) =>
        VersionedRevision(await service.GetRevisionAsync(id, revisionId, cancellationToken), response);

    public static async Task<Results<Created<ArticleRevisionDto>, ValidationProblem, ProblemHttpResult>> StartRevision(
        Guid id, ArticleService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.StartRevisionAsync(id, cancellationToken);
        if (result.Value is not { } created)
        {
            return ToProblem<Created<ArticleRevisionDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(created.Version);
        return TypedResults.Created($"/api/v1/knowledge/articles/{id}/revisions/{created.Revision.Id}", created.Revision);
    }

    public static async Task<Results<Ok<ArticleRevisionDto>, ValidationProblem, ProblemHttpResult>> UpdateRevision(
        Guid id, Guid revisionId, UpdateArticleRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, ArticleService service, HttpResponse response,
        CancellationToken cancellationToken) =>
        VersionedRevision(await service.UpdateRevisionAsync(id, revisionId, request, ifMatch, cancellationToken), response);

    public static async Task<Results<Ok<ArticleRevisionDto>, ValidationProblem, ProblemHttpResult>> SubmitRevision(
        Guid id, Guid revisionId, [FromHeader(Name = "If-Match")] string? ifMatch, ArticleService service, HttpResponse response, CancellationToken cancellationToken) =>
        VersionedRevision(await service.SubmitRevisionAsync(id, revisionId, ifMatch, cancellationToken), response);

    public static async Task<Results<Ok<ArticleRevisionDto>, ValidationProblem, ProblemHttpResult>> ReturnRevision(
        Guid id, Guid revisionId, [FromHeader(Name = "If-Match")] string? ifMatch, ArticleService service, HttpResponse response, CancellationToken cancellationToken) =>
        VersionedRevision(await service.ReturnRevisionAsync(id, revisionId, ifMatch, cancellationToken), response);

    public static async Task<Results<Ok<ArticleDto>, ValidationProblem, ProblemHttpResult>> PublishRevision(
        Guid id, Guid revisionId, [FromHeader(Name = "If-Match")] string? ifMatch, ArticleService service, HttpResponse response, CancellationToken cancellationToken) =>
        Versioned(await service.PublishRevisionAsync(id, revisionId, ifMatch, cancellationToken), response);

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DiscardRevision(
        Guid id, Guid revisionId, [FromHeader(Name = "If-Match")] string? ifMatch, ArticleService service, CancellationToken cancellationToken)
    {
        var result = await service.DiscardRevisionAsync(id, revisionId, ifMatch, cancellationToken);
        return result.Error is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();
    }

    private static Results<Ok<ArticleRevisionDto>, ValidationProblem, ProblemHttpResult> VersionedRevision(KnowledgeResult<VersionedRevision> result, HttpResponse response)
    {
        if (result.Value is not { } revision)
        {
            return ToProblem<Ok<ArticleRevisionDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(revision.Version);
        return TypedResults.Ok(revision.Revision);
    }

    private static Results<Ok<ArticleDto>, ValidationProblem, ProblemHttpResult> Versioned(KnowledgeResult<VersionedArticle> result, HttpResponse response)
    {
        if (result.Value is not { } article)
        {
            return ToProblem<Ok<ArticleDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(article.Version);
        return TypedResults.Ok(article.Article);
    }

    public static async Task<Results<Ok<IReadOnlyList<ArticleWorkItemDto>>, NotFound>> ListWorkItems(Guid id, ArticleLinkService service, CancellationToken cancellationToken) =>
        await service.ListForArticleAsync(id, cancellationToken) is { } list ? TypedResults.Ok(list) : TypedResults.NotFound();

    public static async Task<Results<Ok<IReadOnlyList<ArticleSummaryDto>>, NotFound>> ListForWorkItem(Guid id, ArticleLinkService service, CancellationToken cancellationToken) =>
        await service.ListForWorkItemAsync(id, cancellationToken) is { } list ? TypedResults.Ok(list) : TypedResults.NotFound();

    public static async Task<Results<Ok<ArticleSummaryDto>, ValidationProblem, ProblemHttpResult>> Link(
        Guid id, Guid articleId, ArticleLinkService service, CancellationToken cancellationToken)
    {
        var result = await service.LinkAsync(id, articleId, cancellationToken);
        return result.Value is { } linked ? TypedResults.Ok(linked) : ToProblem<Ok<ArticleSummaryDto>>(result.Error);
    }

    public static async Task<Results<NoContent, NotFound>> Unlink(Guid id, Guid articleId, ArticleLinkService service, CancellationToken cancellationToken) =>
        await service.UnlinkAsync(id, articleId, cancellationToken) ? TypedResults.NoContent() : TypedResults.NotFound();

    /// <summary>Maps a failed result; a missing error (which shouldn't happen) is a server error rather than a success.</summary>
    private static Results<TSuccess, ValidationProblem, ProblemHttpResult> ToProblem<TSuccess>(KnowledgeError? error)
        where TSuccess : IResult => error?.Kind switch
        {
            KnowledgeErrorKind.Validation => TypedResults.ValidationProblem(error.Errors),
            KnowledgeErrorKind.NotFound => Problem(StatusCodes.Status404NotFound, error),
            KnowledgeErrorKind.Forbidden => Problem(StatusCodes.Status403Forbidden, error),
            KnowledgeErrorKind.Conflict => Problem(StatusCodes.Status409Conflict, error),
            KnowledgeErrorKind.PreconditionRequired => Problem(StatusCodes.Status428PreconditionRequired, error),
            KnowledgeErrorKind.PreconditionFailed => Problem(StatusCodes.Status412PreconditionFailed, error),
            _ => TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError),
        };

    private static ProblemHttpResult Problem(int status, KnowledgeError error) =>
        TypedResults.Problem(statusCode: status, detail: error.Errors.Values.First()[0]);
}
