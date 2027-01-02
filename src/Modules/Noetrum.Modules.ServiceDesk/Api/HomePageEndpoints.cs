using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.ServiceDesk.Application;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class HomePageEndpoints
{
    public static async Task<Ok<HomePageDto>> Get(HomePageService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.GetAsync(cancellationToken));

    public static async Task<Results<Ok<HomePageDto>, ValidationProblem, ProblemHttpResult>> Set(SetHomePageRequest request, HomePageService service, CancellationToken cancellationToken)
    {
        var result = await service.SetAsync(request, cancellationToken);
        return result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<HomePageDto>>(result.Error ?? WorkItemError.NotFound);
    }
}
