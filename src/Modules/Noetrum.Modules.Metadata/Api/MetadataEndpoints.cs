using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Authorization;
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

    public static async Task<Results<Ok<TypeDefinitionDto>, NotFound>> GetTypeDefinition(
        string key, MetadataService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetTypeDefinitionAsync(key, cancellationToken) is not { } type)
        {
            return TypedResults.NotFound();
        }

        SetETag(response, type.Version);
        return TypedResults.Ok(type.Type);
    }

    public static async Task<Results<Ok<TypeDefinitionDto>, ValidationProblem, ProblemHttpResult>> UpdateType(
        string key,
        UpdateTypeRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        MetadataService service,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateTypeAsync(key, request, ifMatch, cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem<Ok<TypeDefinitionDto>>(error);
        }

        SetETag(response, result.Value!.Version);
        return TypedResults.Ok(result.Value.Type);
    }

    public static async Task<Results<Ok<FieldDefinitionDto>, NotFound>> GetField(
        string key, string fieldKey, MetadataService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetFieldAsync(key, fieldKey, cancellationToken) is not { } field)
        {
            return TypedResults.NotFound();
        }

        SetETag(response, field.Version);
        return TypedResults.Ok(field.Field);
    }

    public static async Task<Results<Ok<FieldDefinitionDto>, ValidationProblem, ProblemHttpResult>> UpdateField(
        string key,
        string fieldKey,
        UpdateFieldRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        MetadataService service,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateFieldAsync(key, fieldKey, request, ifMatch, cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem<Ok<FieldDefinitionDto>>(error);
        }

        SetETag(response, result.Value!.Version);
        return TypedResults.Ok(result.Value.Field);
    }

    public static async Task<Results<Created<ResolvedTypeDto>, ValidationProblem, ProblemHttpResult>> AddRule(
        string key, AddRuleRequest request, MetadataService service, CancellationToken cancellationToken) =>
        ToCreated(await service.AddRuleAsync(key, request, cancellationToken), _ => $"/api/v1/types/{key}");

    public static async Task<Results<Ok<IReadOnlyList<RuleDefinitionDto>>, NotFound>> ListRules(string key, MetadataService service, CancellationToken cancellationToken) =>
        await service.ListRulesAsync(key, cancellationToken) is { } rules ? TypedResults.Ok(rules) : TypedResults.NotFound();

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

    public static async Task<Ok<IReadOnlyList<ValueListSummaryDto>>> ListValueLists(ValueListService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<ValueListDto>, NotFound>> GetValueList(
        string key, ValueListService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(key, cancellationToken) is not { } list)
        {
            return TypedResults.NotFound();
        }

        SetETag(response, list.Version);
        return TypedResults.Ok(list.List);
    }

    public static async Task<Results<Created<ValueListDto>, ValidationProblem, ProblemHttpResult>> CreateValueList(
        CreateValueListRequest request, ValueListService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem<Created<ValueListDto>>(error);
        }

        SetETag(response, result.Value!.Version);
        return TypedResults.Created($"/api/v1/lists/{result.Value.List.Key}", result.Value.List);
    }

    public static async Task<Results<Ok<ValueListDto>, ValidationProblem, ProblemHttpResult>> UpdateValueList(
        string key,
        UpdateValueListRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        ValueListService service,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(key, request, ifMatch, cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem<Ok<ValueListDto>>(error);
        }

        SetETag(response, result.Value!.Version);
        return TypedResults.Ok(result.Value.List);
    }

    public static async Task<Results<Ok<ValueListDto>, ValidationProblem, ProblemHttpResult>> RenameValueList(
        string key,
        RenameValueListRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        ValueListService service,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.RenameAsync(key, request, ifMatch, cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem<Ok<ValueListDto>>(error);
        }

        SetETag(response, result.Value!.Version);
        return TypedResults.Ok(result.Value.List);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeleteValueList(
        string key, [FromHeader(Name = "If-Match")] string? ifMatch, ValueListService service, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(key, ifMatch, cancellationToken);
        return result.Error is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();
    }

    public static async Task<Results<Ok<LifecycleDto>, ValidationProblem, ProblemHttpResult>> GetLifecycle(
        string key, LifecycleService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.GetAsync(key, cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem<Ok<LifecycleDto>>(error);
        }

        SetETag(response, result.Value!.Version);
        return TypedResults.Ok(result.Value.Lifecycle);
    }

    public static async Task<Results<Ok<LifecycleDto>, ValidationProblem, ProblemHttpResult>> SetLifecycle(
        string key,
        SetLifecycleRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        LifecycleService service,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.SetAsync(key, request, ifMatch, cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem<Ok<LifecycleDto>>(error);
        }

        SetETag(response, result.Value!.Version);
        return TypedResults.Ok(result.Value.Lifecycle);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeleteLifecycle(
        string key, [FromHeader(Name = "If-Match")] string? ifMatch, LifecycleService service, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(key, ifMatch, cancellationToken);
        return result.Error is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();
    }

    private static void SetETag(HttpResponse response, ulong? version)
    {
        if (version is { } v)
        {
            response.Headers.ETag = EntityTag.Format(v);
        }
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
