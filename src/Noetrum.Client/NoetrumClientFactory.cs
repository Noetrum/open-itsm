using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Microsoft.Kiota.Http.HttpClientLibrary.Middleware;

namespace Noetrum.Client;

/// <summary>Creates <see cref="NoetrumClient"/>s. A client is safe to share between threads; keep one for the life of the app.</summary>
public static class NoetrumClientFactory
{
    // Long-lived connections would miss DNS changes.
    private static readonly TimeSpan ConnectionLifetime = TimeSpan.FromMinutes(5);

    /// <summary>A client that signs in with an API key (<c>nk_...</c>) or a fixed access token.</summary>
    public static NoetrumClient Create(Uri baseUrl, string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        return Create(new NoetrumClientOptions { BaseUrl = baseUrl, Token = _ => ValueTask.FromResult(token) });
    }

    /// <summary>A client with its own connections.</summary>
    public static NoetrumClient Create(NoetrumClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var connections = new SocketsHttpHandler { PooledConnectionLifetime = ConnectionLifetime, AllowAutoRedirect = false };
        return Create(options, KiotaClientFactory.Create(CreateHandlers(options), connections));
    }

    /// <summary>
    /// A client on an <see cref="HttpClient"/> of yours, for example from <c>IHttpClientFactory</c>. Give it the
    /// handlers from <see cref="CreateHandlers"/>, or it won't retry when rate-limited or read ETags.
    /// </summary>
    public static NoetrumClient Create(NoetrumClientOptions options, HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClient);
        if (!options.BaseUrl.IsAbsoluteUri || (options.BaseUrl.Scheme != Uri.UriSchemeHttps && options.BaseUrl.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("The base URL must be an absolute http or https address.", nameof(options));
        }

        return new NoetrumClient(new HttpClientRequestAdapter(new TokenProvider(options), httpClient: httpClient) { BaseUrl = options.BaseUrl.ToString().TrimEnd('/') });
    }

    /// <summary>The message handlers a client needs, outermost first.</summary>
    public static IList<DelegatingHandler> CreateHandlers(NoetrumClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Kiota's own retry handler also repeats POSTs after 503 and 504, which could do the work twice.
        return
        [
            new RateLimitRetryHandler(options.MaxRetries, options.MaxRetryDelay, options.TimeProvider),
            .. KiotaClientFactory.CreateDefaultHandlers().Where(h => h is not RetryHandler),
        ];
    }

    private sealed class TokenProvider(NoetrumClientOptions options) : IAuthenticationProvider
    {
        public async Task AuthenticateRequestAsync(RequestInformation request, Dictionary<string, object>? additionalAuthenticationContext = null, CancellationToken cancellationToken = default)
        {
            // A request builder can be pointed at any URL (WithUrl); the token stays with its server.
            if (Uri.Compare(request.URI, options.BaseUrl, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
            {
                return;
            }

            var token = await options.Token(cancellationToken).ConfigureAwait(false);
            request.Headers.Remove("Authorization");
            request.Headers.Add("Authorization", $"Bearer {token}");
        }
    }
}
