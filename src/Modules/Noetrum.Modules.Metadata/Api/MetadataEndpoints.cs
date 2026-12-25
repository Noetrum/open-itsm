using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.Metadata.Application;
using Noetrum.SharedKernel.Concurrency;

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

    public static async Task<Results<Ok<RuleDefinitionDto>, NotFound>> GetRule(
        string key, string ruleKey, MetadataService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetRuleAsync(key, ruleKey, cancellationToken) is not { } rule)
        {
            return TypedResults.NotFound();
        }

        response.Headers.ETag = EntityTag.Format(rule.Version);
        return TypedResults.Ok(rule.Rule);
    }

    public static async Task<Results<Ok<RuleDefinitionDto>, ValidationProblem, ProblemHttpResult>> UpdateRule(
        string key,
        string ruleKey,
        UpdateRuleRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        MetadataService service,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateRuleAsync(key, ruleKey, request, ifMatch, cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem<Ok<RuleDefinitionDto>>(error);
        }

        response.Headers.ETag = EntityTag.Format(result.Value!.Version);
        return TypedResults.Ok(result.Value.Rule);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeleteRule(
        string key, string ruleKey, [FromHeader(Name = "If-Match")] string? ifMatch, MetadataService service, CancellationToken cancellationToken)
    {
        var result = await service.DeleteRuleAsync(key, ruleKey, ifMatch, cancellationToken);
        return result.Error is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();
    }

    public static async Task<Results<Ok<ValidateRecordResponse>, ValidationProblem, ProblemHttpResult>> DryRunRules(
        string key, RuleDryRunRequest request, MetadataService service, CancellationToken cancellationToken)
    {
        var result = await service.DryRunAsync(key, request, cancellationToken);
        return result.Error is { } error ? ToProblem<Ok<ValidateRecordResponse>>(error) : TypedResults.Ok(result.Value);
    }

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
            MetadataErrorKind.PreconditionRequired => TypedResults.Problem(statusCode: StatusCodes.Status428PreconditionRequired, detail: error.Errors.Values.First()[0]),
            MetadataErrorKind.PreconditionFailed => TypedResults.Problem(statusCode: StatusCodes.Status412PreconditionFailed, detail: error.Errors.Values.First()[0]),
            _ => TypedResults.ValidationProblem(error.Errors),
        };
}
