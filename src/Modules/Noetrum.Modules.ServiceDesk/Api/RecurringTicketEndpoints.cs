using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.ServiceDesk.Application;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class RecurringTicketEndpoints
{
    public static async Task<Ok<IReadOnlyList<RecurringTicketDto>>> List(RecurringTicketService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<RecurringTicketDto>, ValidationProblem, ProblemHttpResult>> Get(Guid id, RecurringTicketService service, CancellationToken cancellationToken) =>
        ToOk(await service.GetAsync(id, cancellationToken));

    public static async Task<Results<Created<RecurringTicketDto>, ValidationProblem, ProblemHttpResult>> Create(
        SaveRecurringTicketRequest request, RecurringTicketService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return result.Value is { } value
            ? TypedResults.Created($"/api/v1/recurring-tickets/{value.Id}", value)
            : ToProblem<Created<RecurringTicketDto>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<RecurringTicketDto>, ValidationProblem, ProblemHttpResult>> Update(
        Guid id, SaveRecurringTicketRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, RecurringTicketService service, CancellationToken cancellationToken) =>
        ToOk(await service.UpdateAsync(id, request, ifMatch, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, RecurringTicketService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(id, ifMatch, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    private static Results<Ok<RecurringTicketDto>, ValidationProblem, ProblemHttpResult> ToOk(WorkItemResult<RecurringTicketDto> result) =>
        result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<RecurringTicketDto>>(result.Error ?? WorkItemError.NotFound);
}
