namespace Noetrum.Api.Conventions.Idempotency;

public sealed class IdempotencyOptions
{
    public const string SectionName = "Idempotency";

    /// <summary>How long a key is remembered. Retries after this are treated as new requests.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// A key still marked in progress after this long is treated as abandoned (the original request
    /// crashed or the process stopped) and can be reused. Keep it well above the longest request.
    /// </summary>
    public TimeSpan InProgressTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Requests with larger bodies are rejected when they carry a key.</summary>
    public int MaxRequestBytes { get; set; } = 1024 * 1024;

    /// <summary>Responses larger than this aren't stored; the key is released so a retry runs again.</summary>
    public int MaxResponseBytes { get; set; } = 1024 * 1024;

    internal bool IsValid() => Retention > TimeSpan.Zero && Retention <= TimeSpan.FromDays(30) &&
        InProgressTimeout > TimeSpan.Zero && InProgressTimeout < Retention && MaxRequestBytes > 0 && MaxResponseBytes > 0;
}
