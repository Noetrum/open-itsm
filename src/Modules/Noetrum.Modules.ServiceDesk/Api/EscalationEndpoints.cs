using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.ServiceDesk.Application;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class EscalationEndpoints
{
    public static async Task<Ok<IReadOnlyList<EscalationDestinationDto>>> ListDestinations(EscalationService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListDestinationsAsync(cancellationToken));

    public static async Task<Results<Ok<IReadOnlyList<EscalationDto>>, ValidationProblem, ProblemHttpResult>> List(
        Guid id, EscalationService service, CancellationToken cancellationToken) =>
        ToOk(await service.ListAsync(id, cancellationToken));

    public static async Task<Results<Ok<EscalationDto>, ValidationProblem, ProblemHttpResult>> Send(
        Guid id, EscalateRequest request, EscalationService service, CancellationToken cancellationToken) =>
        ToOk(await service.SendAsync(id, request, cancellationToken));

    public static async Task<Results<Ok<EscalationDto>, ValidationProblem, ProblemHttpResult>> Cancel(
        Guid id, Guid escalationId, EscalationService service, CancellationToken cancellationToken) =>
        ToOk(await service.CancelAsync(id, escalationId, cancellationToken));

    public static async Task<Results<Ok<IReadOnlyList<EscalationDestinationDto>>, ValidationProblem, ProblemHttpResult>> Offer(
        OfferDestinationsRequest request, EscalationDeliveryService service, CancellationToken cancellationToken) =>
        ToOk(await service.OfferAsync(request, cancellationToken));

    public static async Task<Results<Ok<IReadOnlyList<PendingEscalationDto>>, ValidationProblem, ProblemHttpResult>> ListPending(
        EscalationDeliveryService service, CancellationToken cancellationToken) =>
        ToOk(await service.ListPendingAsync(cancellationToken));

    public static async Task<Results<Ok<TrackedEscalationPage>, ValidationProblem, ProblemHttpResult>> ListTracked(
        Guid? after, EscalationDeliveryService service, CancellationToken cancellationToken) =>
        ToOk(await service.ListTrackedAsync(after, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> ReportIssue(
        Guid escalationId, ReportIssueRequest request, EscalationDeliveryService service, CancellationToken cancellationToken) =>
        await service.ReportIssueAsync(escalationId, request, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> ReportFailure(
        Guid escalationId, ReportEscalationFailureRequest request, EscalationDeliveryService service, CancellationToken cancellationToken) =>
        await service.ReportFailureAsync(escalationId, request, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> ToOk<T>(WorkItemResult<T> result) =>
        result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<T>>(result.Error ?? WorkItemError.NotFound);
}
