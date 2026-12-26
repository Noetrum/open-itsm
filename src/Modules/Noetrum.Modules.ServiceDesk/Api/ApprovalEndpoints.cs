using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.SharedKernel.Concurrency;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class ApprovalEndpoints
{
    public static async Task<Results<Ok<IReadOnlyList<ApprovalDto>>, ValidationProblem, ProblemHttpResult>> List(Guid id, ApprovalService service, CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(id, cancellationToken);
        return result.Value is { } approvals ? TypedResults.Ok(approvals) : ToProblem<Ok<IReadOnlyList<ApprovalDto>>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Ok<IReadOnlyList<PendingApprovalDto>>> Mine(ApprovalService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListMineAsync(cancellationToken));

    public static async Task<Results<Created<ApprovalDto>, ValidationProblem, ProblemHttpResult>> Request(
        Guid id, RequestApprovalRequest request, ApprovalService service, CancellationToken cancellationToken)
    {
        var result = await service.RequestAsync(id, request, cancellationToken);
        return result.Value is { } approval
            ? TypedResults.Created($"/api/v1/work-items/{id}/approvals/{approval.Id}", approval)
            : ToProblem<Created<ApprovalDto>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<ApprovalDto>, ValidationProblem, ProblemHttpResult>> Decide(
        Guid id, Guid approvalId, DecideApprovalRequest request, ApprovalService service, CancellationToken cancellationToken)
    {
        var result = await service.DecideAsync(id, approvalId, request, cancellationToken);
        return result.Value is { } approval ? TypedResults.Ok(approval) : ToProblem<Ok<ApprovalDto>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<ApprovalDto>, ValidationProblem, ProblemHttpResult>> Cancel(
        Guid id, Guid approvalId, ApprovalService service, CancellationToken cancellationToken)
    {
        var result = await service.CancelAsync(id, approvalId, cancellationToken);
        return result.Value is { } approval ? TypedResults.Ok(approval) : ToProblem<Ok<ApprovalDto>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Ok<IReadOnlyList<ApprovalPolicyDto>>> ListPolicies(ApprovalPolicyService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<ApprovalPolicyDto>, ProblemHttpResult>> GetPolicy(
        string key, ApprovalPolicyService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(key, cancellationToken) is not { } policy)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: $"Approval policy '{key}' does not exist.");
        }

        response.Headers.ETag = EntityTag.Format(policy.Version);
        return TypedResults.Ok(policy.Policy);
    }

    public static async Task<Results<Created<ApprovalPolicyDto>, ValidationProblem, ProblemHttpResult>> CreatePolicy(
        CreateApprovalPolicyRequest request, ApprovalPolicyService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Value is not { } policy)
        {
            return ToProblem<Created<ApprovalPolicyDto>>(result.Error ?? WorkItemError.NotFound);
        }

        response.Headers.ETag = EntityTag.Format(policy.Version);
        return TypedResults.Created($"/api/v1/approval-policies/{policy.Policy.Key}", policy.Policy);
    }

    public static async Task<Results<Ok<ApprovalPolicyDto>, ValidationProblem, ProblemHttpResult>> UpdatePolicy(
        string key,
        UpdateApprovalPolicyRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        ApprovalPolicyService service,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(key, request, ifMatch, cancellationToken);
        if (result.Value is not { } policy)
        {
            return ToProblem<Ok<ApprovalPolicyDto>>(result.Error ?? WorkItemError.NotFound);
        }

        response.Headers.ETag = EntityTag.Format(policy.Version);
        return TypedResults.Ok(policy.Policy);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeletePolicy(
        string key, [FromHeader(Name = "If-Match")] string? ifMatch, ApprovalPolicyService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(key, ifMatch, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();
}
