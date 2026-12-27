using Microsoft.Kiota.Abstractions;

namespace Noetrum.Client;

/// <summary>Headers the Noetrum API understands.</summary>
public static class RequestConfigurationExtensions
{
    /// <summary>Makes a POST safe to repeat: the server does the work once per key and answers later attempts the same way.</summary>
    public static void IdempotencyKey<T>(this RequestConfiguration<T> request, string key)
        where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        request.Headers.Add("Idempotency-Key", key);
    }
}
