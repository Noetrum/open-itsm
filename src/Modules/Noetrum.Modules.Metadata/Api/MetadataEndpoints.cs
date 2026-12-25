using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.Metadata.Application;

namespace Noetrum.Modules.Metadata.Api;

internal static class MetadataEndpoints
{
    public static async Task<Ok<IReadOnlyList<TypeSummaryDto>>> ListTypes(MetadataService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListTypesAsync(cancellationToken));

    public static async Task<Results<Ok<ResolvedTypeDto>, NotFound>> GetTypeByKey(string key, MetadataService service, CancellationToken cancellationToken) =>
        await service.GetTypeAsync(key, cancellationToken) is { } type ? TypedResults.Ok(type) : TypedResults.NotFound();

    public static async Task<Results<Created<ResolvedTypeDto>, ValidationProblem, ProblemHttpResult>> CreateType(
        CreateTypeRequest request, MetadataService service, CancellationToken cancellationToken) =>
        ToCreated(await service.CreateTypeAsync(request, cancellationToken), type => $"/api/v1/types/{type.Key}");

    public static async Task<Results<Created<ResolvedTypeDto>, ValidationProblem, ProblemHttpResult>> AddField(
        string key, AddFieldRequest request, MetadataService service, CancellationToken cancellationToken) =>
        ToCreated(await service.AddFieldAsync(key, request, cancellationToken), _ => $"/api/v1/types/{key}");

    public static async Task<Results<Created<ResolvedTypeDto>, ValidationProblem, ProblemHttpResult>> AddRule(
        string key, AddRuleRequest request, MetadataService service, CancellationToken cancellationToken) =>
        ToCreated(await service.AddRuleAsync(key, request, cancellationToken), _ => $"/api/v1/types/{key}");

    public static async Task<Results<Ok<ValidateRecordResponse>, ValidationProblem, ProblemHttpResult>> ValidateRecord(
        string key, ValidateRecordRequest request, MetadataService service, CancellationToken cancellationToken)
    {
        var result = await service.ValidateRecordAsync(key, request, cancellationToken);
        return result.Error is { } error ? ToProblem<Ok<ValidateRecordResponse>>(error) : TypedResults.Ok(result.Value);
    }

    private static Results<Created<T>, ValidationProblem, ProblemHttpResult> ToCreated<T>(MetadataResult<T> result, Func<T, string> location) =>
        result.Error is { } error ? ToProblem<Created<T>>(error) : TypedResults.Created(location(result.Value!), result.Value);

    private static Results<TSuccess, ValidationProblem, ProblemHttpResult> ToProblem<TSuccess>(MetadataError error)
        where TSuccess : IResult => error.Kind switch
        {
            MetadataErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: error.Errors.Values.First()[0]),
            MetadataErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Errors.Values.First()[0]),
            _ => TypedResults.ValidationProblem(error.Errors),
        };
}
