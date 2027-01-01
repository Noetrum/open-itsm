using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.Notifications.Application;

namespace Noetrum.Modules.Notifications.Api;

internal static class AnnouncementEndpoints
{
    public static async Task<Ok<IReadOnlyList<AnnouncementDto>>> ListCurrent(AnnouncementService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListCurrentAsync(cancellationToken));

    public static async Task<Ok<IReadOnlyList<ManagedAnnouncementDto>>> List(AnnouncementService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Created<ManagedAnnouncementDto>, ValidationProblem, ProblemHttpResult>> Create(
        SaveAnnouncementRequest request, AnnouncementService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return result.Value is { } value ? TypedResults.Created($"/api/v1/announcements/{value.Id}", value) : ToProblem<Created<ManagedAnnouncementDto>>(result.Error);
    }

    public static async Task<Results<Ok<ManagedAnnouncementDto>, ValidationProblem, ProblemHttpResult>> Update(
        Guid id, SaveAnnouncementRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, AnnouncementService service, CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(id, request, ifMatch, cancellationToken);
        return result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<ManagedAnnouncementDto>>(result.Error);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, AnnouncementService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(id, ifMatch, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    /// <summary>A missing error (which shouldn't happen) is a server error rather than a success.</summary>
    private static Results<T, ValidationProblem, ProblemHttpResult> ToProblem<T>(AnnouncementError? error)
        where T : IResult =>
        error?.Kind switch
        {
            AnnouncementErrorKind.Validation => TypedResults.ValidationProblem(error.Errors?.ToDictionary() ?? []),
            AnnouncementErrorKind.NotFound => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: error.Message),
            AnnouncementErrorKind.PreconditionRequired => TypedResults.Problem(statusCode: StatusCodes.Status428PreconditionRequired, detail: error.Message),
            AnnouncementErrorKind.PreconditionFailed => TypedResults.Problem(statusCode: StatusCodes.Status412PreconditionFailed, detail: error.Message),
            _ => TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError),
        };
}
