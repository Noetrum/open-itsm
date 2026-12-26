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
        ArticleStatus? status, ArticleAudience? audience, string? q, Guid? before, int? limit, ArticleService service, CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(new ArticleQuery(status, audience, q, before, limit), cancellationToken);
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

    private static Results<Ok<ArticleDto>, ValidationProblem, ProblemHttpResult> Versioned(KnowledgeResult<VersionedArticle> result, HttpResponse response)
    {
        if (result.Value is not { } article)
        {
            return ToProblem<Ok<ArticleDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(article.Version);
        return TypedResults.Ok(article.Article);
    }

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
