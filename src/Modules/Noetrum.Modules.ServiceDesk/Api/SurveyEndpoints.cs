using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.ServiceDesk.Application;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class SurveyEndpoints
{
    public static async Task<Results<Ok<SurveyDto>, ValidationProblem, ProblemHttpResult>> Get(Guid id, SurveyService service, CancellationToken cancellationToken) =>
        ToResult(await service.GetAsync(id, cancellationToken));

    public static async Task<Results<Ok<SurveyDto>, ValidationProblem, ProblemHttpResult>> Answer(
        Guid id, AnswerSurveyRequest request, SurveyService service, CancellationToken cancellationToken) =>
        ToResult(await service.AnswerAsync(id, request, cancellationToken));

    public static async Task<Results<Ok<IReadOnlyList<SurveyResultDto>>, ValidationProblem, ProblemHttpResult>> List(
        string? coreType, int? days, int? maxScore, SurveyService service, CancellationToken cancellationToken) =>
        ToResult(await service.ListAsync(coreType, days, maxScore, cancellationToken));

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> ToResult<T>(WorkItemResult<T> result)
        where T : class =>
        result.Value is { } value ? TypedResults.Ok(value) : WorkItemEndpoints.ToProblem<Ok<T>>(result.Error ?? WorkItemError.NotFound);
}
