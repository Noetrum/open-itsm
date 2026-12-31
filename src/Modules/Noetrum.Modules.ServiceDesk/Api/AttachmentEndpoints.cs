using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class AttachmentEndpoints
{
    /// <summary>For files both ways: what a client says a file is can't be trusted, so it isn't kept or repeated.</summary>
    public const string ContentType = "application/octet-stream";

    public static async Task<Results<Ok<IReadOnlyList<AttachmentDto>>, ValidationProblem, ProblemHttpResult>> List(
        Guid id, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.ListAttachmentsAsync(id, cancellationToken);
        return result.Value is { } files ? TypedResults.Ok(files) : WorkItemEndpoints.ToProblem<Ok<IReadOnlyList<AttachmentDto>>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<Created<AttachmentDto>, ValidationProblem, ProblemHttpResult>> Add(
        Guid id, string? fileName, NoteVisibility? visibility, HttpRequest request, WorkItemService service, CancellationToken cancellationToken)
    {
        var result = await service.AddAttachmentAsync(id, fileName, visibility, request.Body, cancellationToken);
        return result.Value is { } file
            ? TypedResults.Created($"/api/v1/work-items/{id}/attachments/{file.Id}", file)
            : WorkItemEndpoints.ToProblem<Created<AttachmentDto>>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<FileContentHttpResult, ValidationProblem, ProblemHttpResult>> Download(
        Guid id, Guid attachmentId, WorkItemService service, CancellationToken cancellationToken)
    {
        // A download name makes it "Content-Disposition: attachment".
        var result = await service.ReadAttachmentAsync(id, attachmentId, cancellationToken);
        return result.Value is { } file
            ? TypedResults.File(file.Content, ContentType, file.FileName)
            : WorkItemEndpoints.ToProblem<FileContentHttpResult>(result.Error ?? WorkItemError.NotFound);
    }

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Remove(
        Guid id, Guid attachmentId, WorkItemService service, CancellationToken cancellationToken) =>
        await service.RemoveAttachmentAsync(id, attachmentId, cancellationToken) is { } error ? WorkItemEndpoints.ToProblem<NoContent>(error) : TypedResults.NoContent();
}
