using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.ServiceDesk.Application;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class SavedViewEndpoints
{
    public static async Task<Ok<IReadOnlyList<SavedViewDto>>> List(SavedViewService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Created<SavedViewDto>, ValidationProblem, ProblemHttpResult>> Create(
        SaveViewRequest request, SavedViewService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return result.Value is { } view
            ? TypedResults.Created($"/api/v1/me/work-item-views/{view.Id}", view)
            : ToProblem<Created<SavedViewDto>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Ok<SavedViewDto>, ValidationProblem, ProblemHttpResult>> Update(
        Guid id, SaveViewRequest request, SavedViewService service, CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(id, request, cancellationToken);
        return result.Value is { } view ? TypedResults.Ok(view) : ToProblem<Ok<SavedViewDto>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(Guid id, SavedViewService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(id, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();
}
