using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;

namespace Noetrum.Connectors.Chat;

/// <summary>The channel can't be posted to now; the message should be tried again later.</summary>
internal sealed class ChatUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Posts messages to channel webhooks, at the pace Teams and Slack allow.</summary>
internal sealed partial class ChatSender(IHttpClientFactory httpClientFactory, TimeProvider timeProvider, ILogger<ChatSender> logger)
{
    public const string HttpClientName = "Chat";
    public const int MaxAttempts = 3;

    /// <summary>Slack takes about one message per second for each webhook; Teams takes more.</summary>
    private static readonly TimeSpan Pace = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(1);

    /// <returns>False when the message itself was refused, so that sending it again is pointless.</returns>
    public async Task<bool> SendAsync(ChannelOptions channel, ChatMessage message, CancellationToken cancellationToken)
    {
        var http = httpClientFactory.CreateClient(HttpClientName);
        for (var attempt = 1; ; attempt++)
        {
            await Task.Delay(Pace, timeProvider, cancellationToken);
            TimeSpan? retryAfter = null;
            string problem;
            try
            {
                using var response = await http.PostAsJsonAsync(channel.WebhookUrl, message.ToPayload(channel.Kind!.Value), cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    LogSent(logger, message.Number, channel.Name);
                    return true;
                }

                if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge)
                {
                    LogRefused(logger, channel.Name, message.Number, (int)response.StatusCode);
                    return false;
                }

                if (response.StatusCode is not HttpStatusCode.TooManyRequests && (int)response.StatusCode < 500)
                {
                    throw new ChatUnavailableException($"The webhook answered {(int)response.StatusCode}. Check that its address is right and that it's still active.");
                }

                problem = $"The webhook answered {(int)response.StatusCode}.";
                retryAfter = response.Headers.RetryAfter is { } header ? header.Delta ?? header.Date - timeProvider.GetUtcNow() : null;
            }
            catch (HttpRequestException ex)
            {
                // Only the kind of error: the full one can name the address.
                problem = $"The webhook couldn't be reached ({ex.HttpRequestError}).";
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                problem = "The webhook didn't answer in time.";
            }

            if (attempt == MaxAttempts || retryAfter > MaxRetryDelay)
            {
                throw new ChatUnavailableException(problem);
            }

            var delay = retryAfter is { } wait && wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(Math.Pow(2, attempt));
            LogRetrying(logger, channel.Name, problem, delay);
            await Task.Delay(delay, timeProvider, cancellationToken);
        }
    }

    [LoggerMessage(EventId = 300, Level = LogLevel.Information, Message = "Posted {Number} to {Channel}")]
    private static partial void LogSent(ILogger logger, string number, string channel);

    [LoggerMessage(EventId = 301, Level = LogLevel.Error, Message = "{Channel} refused the message about {Number} with {Status}; it won't be sent again")]
    private static partial void LogRefused(ILogger logger, string channel, string number, int status);

    [LoggerMessage(EventId = 302, Level = LogLevel.Warning, Message = "Posting to {Channel} failed: {Problem} Trying again in {Delay}")]
    private static partial void LogRetrying(ILogger logger, string channel, string problem, TimeSpan delay);
}
