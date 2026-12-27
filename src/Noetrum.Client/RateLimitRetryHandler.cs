using System.Net;

namespace Noetrum.Client;

/// <summary>
/// Sends a request refused with 429 again after <c>Retry-After</c>. That's safe for every method, because a refused
/// request wasn't processed. Nothing else is retried: after a 503 or 504 a POST may have gone through.
/// </summary>
public sealed class RateLimitRetryHandler(int maxRetries, TimeSpan maxDelay, TimeProvider timeProvider) : DelegatingHandler
{
    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Content is { } content)
        {
            // So the body can be sent more than once.
            await content.LoadIntoBufferAsync(cancellationToken).ConfigureAwait(false);
        }

        for (var attempt = 0; ; attempt++)
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.TooManyRequests || attempt >= maxRetries)
            {
                return response;
            }

            var delay = DelayFor(response, attempt);
            if (delay > maxDelay)
            {
                return response;
            }

            response.Dispose();
            await Task.Delay(delay, timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    private TimeSpan DelayFor(HttpResponseMessage response, int attempt)
    {
        var delay = response.Headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - timeProvider.GetUtcNow(),
            _ => TimeSpan.FromSeconds(1 << Math.Min(attempt, 10)),
        };
        return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
    }
}
