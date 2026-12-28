using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.Sla.Application;
using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.Modules.Sla.Api;

internal static class SlaEndpoints
{
    public static async Task<Ok<IReadOnlyList<SlaCalendarDto>>> ListCalendars(SlaCalendarService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<SlaCalendarDto>, NotFound>> GetCalendar(string key, SlaCalendarService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(key, cancellationToken) is not { } calendar)
        {
            return TypedResults.NotFound();
        }

        response.Headers.ETag = EntityTag.Format(calendar.Version);
        return TypedResults.Ok(calendar.Calendar);
    }

    public static async Task<Results<Created<SlaCalendarDto>, ValidationProblem, ProblemHttpResult>> CreateCalendar(
        CreateSlaCalendarRequest request, SlaCalendarService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Value is not { } created)
        {
            return ToProblem<Created<SlaCalendarDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(created.Version);
        return TypedResults.Created($"/api/v1/sla/calendars/{created.Calendar.Key}", created.Calendar);
    }

    public static async Task<Results<Ok<SlaCalendarDto>, ValidationProblem, ProblemHttpResult>> UpdateCalendar(
        string key,
        UpdateSlaCalendarRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        SlaCalendarService service,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(key, request, ifMatch, cancellationToken);
        if (result.Value is not { } updated)
        {
            return ToProblem<Ok<SlaCalendarDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(updated.Version);
        return TypedResults.Ok(updated.Calendar);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeleteCalendar(
        string key, [FromHeader(Name = "If-Match")] string? ifMatch, SlaCalendarService service, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(key, ifMatch, cancellationToken);
        return result.Error is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();
    }

    public static async Task<Ok<IReadOnlyList<SlaPolicyDto>>> ListPolicies(SlaPolicyService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<SlaPolicyDto>, NotFound>> GetPolicy(string key, SlaPolicyService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(key, cancellationToken) is not { } policy)
        {
            return TypedResults.NotFound();
        }

        response.Headers.ETag = EntityTag.Format(policy.Version);
        return TypedResults.Ok(policy.Policy);
    }

    public static async Task<Results<Created<SlaPolicyDto>, ValidationProblem, ProblemHttpResult>> CreatePolicy(
        CreateSlaPolicyRequest request, SlaPolicyService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Value is not { } created)
        {
            return ToProblem<Created<SlaPolicyDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(created.Version);
        return TypedResults.Created($"/api/v1/sla/policies/{created.Policy.Key}", created.Policy);
    }

    public static async Task<Results<Ok<SlaPolicyDto>, ValidationProblem, ProblemHttpResult>> UpdatePolicy(
        string key,
        UpdateSlaPolicyRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        SlaPolicyService service,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(key, request, ifMatch, cancellationToken);
        if (result.Value is not { } updated)
        {
            return ToProblem<Ok<SlaPolicyDto>>(result.Error);
        }

        response.Headers.ETag = EntityTag.Format(updated.Version);
        return TypedResults.Ok(updated.Policy);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeletePolicy(
        string key, [FromHeader(Name = "If-Match")] string? ifMatch, SlaPolicyService service, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(key, ifMatch, cancellationToken);
        return result.Error is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();
    }

    public static async Task<Results<Ok<WorkItemSlaDto>, NotFound>> GetWorkItemSla(Guid id, WorkItemSlaService service, CancellationToken cancellationToken) =>
        await service.GetAsync(id, cancellationToken) is { } sla ? TypedResults.Ok(sla) : TypedResults.NotFound();

    public static async Task<Results<Ok<IReadOnlyList<WorkItemSlaDto>>, ValidationProblem, ProblemHttpResult>> ListWorkItemSla(
        [FromQuery] Guid[] id, WorkItemSlaService service, CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(id, cancellationToken);
        return result.Value is { } timers ? TypedResults.Ok(timers) : ToProblem<Ok<IReadOnlyList<WorkItemSlaDto>>>(result.Error);
    }

    /// <summary>Maps a failed result; a missing error (which shouldn't happen) is a server error rather than a success.</summary>
    private static Results<TSuccess, ValidationProblem, ProblemHttpResult> ToProblem<TSuccess>(SlaError? error)
        where TSuccess : IResult => error?.Kind switch
        {
            SlaErrorKind.Validation => TypedResults.ValidationProblem(error.Errors),
            SlaErrorKind.NotFound => Problem(StatusCodes.Status404NotFound, error),
            SlaErrorKind.Conflict => Problem(StatusCodes.Status409Conflict, error),
            SlaErrorKind.PreconditionRequired => Problem(StatusCodes.Status428PreconditionRequired, error),
            SlaErrorKind.PreconditionFailed => Problem(StatusCodes.Status412PreconditionFailed, error),
            _ => TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError),
        };

    private static ProblemHttpResult Problem(int status, SlaError error) =>
        TypedResults.Problem(statusCode: status, detail: error.Errors.Values.First()[0]);
}
