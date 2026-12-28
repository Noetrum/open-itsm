using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.Settings.Application;

namespace Noetrum.Modules.Settings.Api;

internal static class SettingsEndpoints
{
    public static async Task<Ok<IReadOnlyList<SystemSettingDto>>> List(SystemSettingsService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Ok<SystemSettingDto>, NotFound>> Get(string key, SystemSettingsService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(key, cancellationToken) is not { } setting)
        {
            return TypedResults.NotFound();
        }

        response.Headers.ETag = setting.Etag;
        return TypedResults.Ok(setting);
    }

    public static async Task<Results<Ok<SystemSettingDto>, ValidationProblem, ProblemHttpResult>> Update(
        string key,
        UpdateSystemSettingRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        SystemSettingsService service,
        HttpResponse response,
        CancellationToken cancellationToken) =>
        ToResponse(await service.UpdateAsync(key, request, ifMatch, cancellationToken), response);

    public static async Task<Results<Ok<SystemSettingDto>, ValidationProblem, ProblemHttpResult>> Reset(
        string key,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        SystemSettingsService service,
        HttpResponse response,
        CancellationToken cancellationToken) =>
        ToResponse(await service.ResetAsync(key, ifMatch, cancellationToken), response);

    /// <summary>Maps the result; a missing error (which shouldn't happen) is a server error rather than a success.</summary>
    private static Results<Ok<SystemSettingDto>, ValidationProblem, ProblemHttpResult> ToResponse(SettingsResult result, HttpResponse response)
    {
        if (result.Value is { } setting)
        {
            response.Headers.ETag = setting.Etag;
            return TypedResults.Ok(setting);
        }

        return result.Error?.Kind switch
        {
            SettingsErrorKind.Validation => TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["value"] = [result.Error.Message] }),
            SettingsErrorKind.NotFound => Problem(StatusCodes.Status404NotFound, result.Error),
            SettingsErrorKind.PreconditionRequired => Problem(StatusCodes.Status428PreconditionRequired, result.Error),
            SettingsErrorKind.PreconditionFailed => Problem(StatusCodes.Status412PreconditionFailed, result.Error),
            _ => TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError),
        };
    }

    private static ProblemHttpResult Problem(int status, SettingsError error) => TypedResults.Problem(statusCode: status, detail: error.Message);
}
