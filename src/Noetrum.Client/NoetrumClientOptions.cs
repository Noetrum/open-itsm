namespace Noetrum.Client;

/// <summary>How to reach a Noetrum server and sign in to it.</summary>
public sealed class NoetrumClientOptions
{
    /// <summary>The server's address, such as <c>https://itsm.example.com</c>. The token is only ever sent there.</summary>
    public required Uri BaseUrl { get; init; }

    /// <summary>Returns an API key (<c>nk_...</c>) or OAuth access token. Called for every request, so it can refresh tokens.</summary>
    public required Func<CancellationToken, ValueTask<string>> Token { get; init; }

    /// <summary>How many times a request refused with 429 is sent again, after the server's <c>Retry-After</c>.</summary>
    public int MaxRetries { get; init; } = 2;

    /// <summary>The longest wait before a retry; when the server asks for more, the 429 is reported instead.</summary>
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The clock retries wait on.</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}
