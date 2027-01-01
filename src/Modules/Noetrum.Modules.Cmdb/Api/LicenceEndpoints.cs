using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.Cmdb.Application;
using static Noetrum.Modules.Cmdb.Api.CmdbEndpoints;

namespace Noetrum.Modules.Cmdb.Api;

internal static class LicenceEndpoints
{
    public static async Task<Ok<IReadOnlyList<LicenceSummary>>> List(LicenceService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<LicenceDto>, ValidationProblem, ProblemHttpResult>> Get(Guid id, LicenceService service, CancellationToken cancellationToken) =>
        ToOk(await service.GetAsync(id, cancellationToken));

    public static async Task<Results<Created<LicenceDto>, ValidationProblem, ProblemHttpResult>> Create(SaveLicenceRequest request, LicenceService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return result.Value is { } licence ? TypedResults.Created($"/api/v1/cmdb/licences/{licence.Id}", licence) : ToProblem<Created<LicenceDto>>(result.Error);
    }

    public static async Task<Results<Ok<LicenceDto>, ValidationProblem, ProblemHttpResult>> Update(
        Guid id, SaveLicenceRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, LicenceService service, CancellationToken cancellationToken) =>
        ToOk(await service.UpdateAsync(id, request, ifMatch, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, LicenceService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(id, ifMatch, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    private static Results<Ok<T>, ValidationProblem, ProblemHttpResult> ToOk<T>(CmdbResult<T> result) =>
        result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<T>>(result.Error);
}
