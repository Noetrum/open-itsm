using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Application.Words;

namespace Noetrum.Modules.Notifications.Api;

internal static class NotificationEndpoints
{
    public static async Task<Results<Ok<NotificationPage>, ValidationProblem>> List(
        bool? unread, Guid? before, int? limit, NotificationService service, CancellationToken cancellationToken) =>
        await service.ListAsync(unread == true, before, limit, cancellationToken) is { } page
            ? TypedResults.Ok(page)
            : TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["limit"] = [$"limit must be between 1 and {NotificationService.MaxPageSize}."] });

    public static async Task<Results<NoContent, NotFound>> MarkRead(Guid id, NotificationService service, CancellationToken cancellationToken) =>
        await service.MarkReadAsync(id, cancellationToken) ? TypedResults.NoContent() : TypedResults.NotFound();

    public static async Task<NoContent> MarkAllRead(NotificationService service, CancellationToken cancellationToken)
    {
        await service.MarkAllReadAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    public static async Task<Ok<NotificationPreferencesDto>> GetPreferences(NotificationService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.GetPreferencesAsync(cancellationToken));

    public static async Task<Results<Ok<NotificationPreferencesDto>, ValidationProblem>> UpdatePreferences(
        UpdateNotificationPreferencesRequest request, NotificationService service, CancellationToken cancellationToken) =>
        await service.UpdatePreferencesAsync(request, cancellationToken) is { } preferences
            ? TypedResults.Ok(preferences)
            : TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["emailMuted"] = ["Only people have notification settings, and every kind must be a known one."] });

    public static async Task<Results<Ok<NotificationPreferencesDto>, ValidationProblem>> SetLanguage(
        SetNotificationLanguageRequest request, NotificationService service, CancellationToken cancellationToken) =>
        await service.SetLanguageAsync(request, cancellationToken) is { } preferences
            ? TypedResults.Ok(preferences)
            : TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["language"] = [$"Only people have notification settings, and the language must be one of {string.Join(", ", NotificationWords.Languages)}."] });
}
