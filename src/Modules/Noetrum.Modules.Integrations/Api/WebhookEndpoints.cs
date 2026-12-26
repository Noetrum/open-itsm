using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.Integrations.Application;
using Noetrum.SharedKernel.Concurrency;
using static Noetrum.Modules.Integrations.Api.IntegrationClientEndpoints;

namespace Noetrum.Modules.Integrations.Api;

internal static class WebhookEndpoints
{
    public static async Task<Ok<IReadOnlyList<WebhookDto>>> List(string? clientId, WebhookService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(clientId, cancellationToken));

    public static async Task<Results<Ok<WebhookDto>, NotFound>> Get(Guid id, WebhookService service, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await service.GetAsync(id, cancellationToken) is not { } found)
        {
            return TypedResults.NotFound();
        }

        response.Headers.ETag = EntityTag.Format(found.Version);
        return TypedResults.Ok(found.Value);
    }

    public static async Task<Results<Created<CreatedWebhookDto>, ValidationProblem, ProblemHttpResult>> Create(
        CreateWebhookRequest request, WebhookService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        if (result.Value is not { } created)
        {
            return ToProblem<Created<CreatedWebhookDto>>(result.Error);
        }

        // The secret is in this body only; keep it out of caches.
        response.Headers.CacheControl = "no-store";
        response.Headers.ETag = EntityTag.Format(created.Version);
        return TypedResults.Created($"/api/v1/integrations/webhooks/{created.Value.Webhook.Id}", created.Value);
    }

    public static async Task<Results<Ok<WebhookDto>, ValidationProblem, ProblemHttpResult>> Update(
        Guid id,
        UpdateWebhookRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        WebhookService service,
        HttpResponse response,
        CancellationToken cancellationToken) =>
        WithETag(await service.UpdateAsync(id, request, ifMatch, cancellationToken), response);

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, WebhookService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.DeleteAsync(id, ifMatch, cancellationToken));

    public static async Task<Results<Ok<WebhookSecretDto>, ValidationProblem, ProblemHttpResult>> RotateSecret(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, WebhookService service, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = WithETag(await service.RotateSecretAsync(id, ifMatch, cancellationToken), response);
        response.Headers.CacheControl = "no-store";
        return result;
    }

    public static async Task<Results<Ok<IReadOnlyList<WebhookDeliveryDto>>, ValidationProblem, ProblemHttpResult>> ListDeliveries(
        Guid id, WebhookDeliveryState? status, int? limit, WebhookService service, CancellationToken cancellationToken)
    {
        var result = await service.ListDeliveriesAsync(id, status, limit, cancellationToken);
        return result.Value is { } deliveries ? TypedResults.Ok(deliveries) : ToProblem<Ok<IReadOnlyList<WebhookDeliveryDto>>>(result.Error);
    }

    public static async Task<Results<Ok<WebhookDeliveryDto>, ValidationProblem, ProblemHttpResult>> Redeliver(
        Guid id, Guid deliveryId, WebhookService service, CancellationToken cancellationToken)
    {
        var result = await service.RedeliverAsync(id, deliveryId, cancellationToken);
        return result.Value is { } delivery ? TypedResults.Ok(delivery) : ToProblem<Ok<WebhookDeliveryDto>>(result.Error);
    }

    public static async Task<Results<Ok<EventPage>, ValidationProblem, ProblemHttpResult>> ReadEvents(
        long? after, int? limit, string? types, EventFeedService service, CancellationToken cancellationToken)
    {
        var result = await service.ReadAsync(after, limit, types, cancellationToken);
        return result.Value is { } page ? TypedResults.Ok(page) : ToProblem<Ok<EventPage>>(result.Error);
    }
}
