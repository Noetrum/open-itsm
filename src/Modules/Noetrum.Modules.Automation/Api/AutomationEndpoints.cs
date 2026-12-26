using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.Automation.Application;
using Noetrum.Modules.Integrations.Contracts;
using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.Modules.Automation.Api;

internal static class AutomationEndpoints
{
    public static async Task<Ok<IReadOnlyList<WebhookTarget>>> ListWebhookTargets(IWebhookTargets targets, CancellationToken cancellationToken) =>
        TypedResults.Ok(await targets.ListAsync(cancellationToken));

    public static async Task<Ok<IReadOnlyList<AutomationRuleDto>>> ListRules(AutomationRuleService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<AutomationRuleDto>, NotFound>> GetRule(string key, AutomationRuleService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(key, cancellationToken) is not { } rule)
        {
            return TypedResults.NotFound();
        }

        response.Headers.ETag = EntityTag.Format(rule.Version);
        return TypedResults.Ok(rule.Rule);
    }

    public static async Task<Results<Created<AutomationRuleDto>, ValidationProblem, ProblemHttpResult>> CreateRule(
        CreateAutomationRuleRequest request, AutomationRuleService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem<Created<AutomationRuleDto>>(error);
        }

        response.Headers.ETag = EntityTag.Format(result.Value!.Version);
        return TypedResults.Created($"/api/v1/automation/rules/{result.Value.Rule.Key}", result.Value.Rule);
    }

    public static async Task<Results<Ok<AutomationRuleDto>, ValidationProblem, ProblemHttpResult>> UpdateRule(
        string key,
        UpdateAutomationRuleRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        AutomationRuleService service,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(key, request, ifMatch, cancellationToken);
        if (result.Error is { } error)
        {
            return ToProblem<Ok<AutomationRuleDto>>(error);
        }

        response.Headers.ETag = EntityTag.Format(result.Value!.Version);
        return TypedResults.Ok(result.Value.Rule);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeleteRule(
        string key, [FromHeader(Name = "If-Match")] string? ifMatch, AutomationRuleService service, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(key, ifMatch, cancellationToken);
        return result.Error is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();
    }

    public static async Task<Results<Ok<AutomationTestResponse>, ValidationProblem, ProblemHttpResult>> TestRule(
        AutomationTestRequest request, AutomationRuleService service, AutomationEngine engine, CancellationToken cancellationToken)
    {
        var result = await service.TestAsync(request, engine, cancellationToken);
        return result.Error is { } error ? ToProblem<Ok<AutomationTestResponse>>(error) : TypedResults.Ok(result.Value);
    }

    public static async Task<Results<Ok<AutomationRunPage>, ValidationProblem, ProblemHttpResult>> ListRuns(
        string? ruleKey, Guid? workItemId, Guid? before, int? limit, AutomationRuleService service, CancellationToken cancellationToken)
    {
        var result = await service.ListRunsAsync(ruleKey, workItemId, before, limit, cancellationToken);
        return result.Error is { } error ? ToProblem<Ok<AutomationRunPage>>(error) : TypedResults.Ok(result.Value);
    }

    private static Results<TSuccess, ValidationProblem, ProblemHttpResult> ToProblem<TSuccess>(AutomationError error)
        where TSuccess : IResult => error.Kind switch
        {
            AutomationErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: error.Errors.Values.First()[0]),
            AutomationErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Errors.Values.First()[0]),
            AutomationErrorKind.PreconditionRequired => TypedResults.Problem(statusCode: StatusCodes.Status428PreconditionRequired, detail: error.Errors.Values.First()[0]),
            AutomationErrorKind.PreconditionFailed => TypedResults.Problem(statusCode: StatusCodes.Status412PreconditionFailed, detail: error.Errors.Values.First()[0]),
            _ => TypedResults.ValidationProblem(error.Errors),
        };
}
