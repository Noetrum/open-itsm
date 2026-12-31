using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.ServiceDesk.Application;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class WatcherEndpoints
{
    public static async Task<Results<Ok<WatchersDto>, ValidationProblem, ProblemHttpResult>> Get(Guid id, WatcherService service, CancellationToken cancellationToken) =>
        ToResult(await service.GetAsync(id, cancellationToken));

    public static async Task<Results<Ok<WatchersDto>, ValidationProblem, ProblemHttpResult>> Watch(Guid id, WatcherService service, CancellationToken cancellationToken) =>
        ToResult(await service.WatchAsync(id, cancellationToken));

    public static async Task<Results<Ok<WatchersDto>, ValidationProblem, ProblemHttpResult>> StopWatching(Guid id, WatcherService service, CancellationToken cancellationToken) =>
        ToResult(await service.StopWatchingAsync(id, cancellationToken));

    public static async Task<Results<Ok<WatchersDto>, ValidationProblem, ProblemHttpResult>> Add(
        Guid id, Guid personId, WatcherService service, CancellationToken cancellationToken) =>
        ToResult(await service.AddAsync(id, personId, cancellationToken));

    public static async Task<Results<Ok<WatchersDto>, ValidationProblem, ProblemHttpResult>> Remove(
        Guid id, Guid personId, WatcherService service, CancellationToken cancellationToken) =>
        ToResult(await service.RemoveAsync(id, personId, cancellationToken));

    private static Results<Ok<WatchersDto>, ValidationProblem, ProblemHttpResult> ToResult(WorkItemResult<WatchersDto> result) =>
        result.Value is { } watchers ? TypedResults.Ok(watchers) : WorkItemEndpoints.ToProblem<Ok<WatchersDto>>(result.Error ?? WorkItemError.NotFound);
}
