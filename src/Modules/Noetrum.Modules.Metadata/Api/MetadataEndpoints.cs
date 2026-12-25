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

    public static async Task<IResult> CreateType(CreateTypeRequest request, MetadataService service, CancellationToken cancellationToken) =>
        ToResult(await service.CreateTypeAsync(request, cancellationToken), created: type => $"/api/v1/types/{type.Key}");

    public static async Task<IResult> AddField(string key, AddFieldRequest request, MetadataService service, CancellationToken cancellationToken) =>
        ToResult(await service.AddFieldAsync(key, request, cancellationToken), created: _ => $"/api/v1/types/{key}");

    public static async Task<IResult> AddRule(string key, AddRuleRequest request, MetadataService service, CancellationToken cancellationToken) =>
        ToResult(await service.AddRuleAsync(key, request, cancellationToken), created: _ => $"/api/v1/types/{key}");

    public static async Task<IResult> ValidateRecord(string key, ValidateRecordRequest request, MetadataService service, CancellationToken cancellationToken) =>
        ToResult(await service.ValidateRecordAsync(key, request, cancellationToken), created: null);

    private static IResult ToResult<T>(MetadataResult<T> result, Func<T, string>? created)
    {
        if (result.Error is { } error)
        {
            return error.Kind switch
            {
                MetadataErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: error.Errors.Values.First()[0]),
                MetadataErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Errors.Values.First()[0]),
                _ => TypedResults.ValidationProblem(error.Errors),
            };
        }

        return created is null ? TypedResults.Ok(result.Value) : TypedResults.Created(created(result.Value!), result.Value);
    }
}
