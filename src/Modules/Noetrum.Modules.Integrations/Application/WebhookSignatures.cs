using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// Signatures in the Standard Webhooks format: <c>webhook-signature: v1,&lt;base64 HMAC-SHA256&gt;</c> over
/// <c>{webhook-id}.{webhook-timestamp}.{body}</c>, keyed with the bytes of the <c>whsec_</c> secret. Receivers
/// should check it in constant time and reject stale timestamps to stop replays.
/// </summary>
public static class WebhookSignatures
{
    public const string SecretPrefix = "whsec_";

    public static string NewSecret() => SecretPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public static string Sign(string secret, string messageId, long timestamp, string body)
    {
        ArgumentNullException.ThrowIfNull(secret);
        var key = Convert.FromBase64String(secret.StartsWith(SecretPrefix, StringComparison.Ordinal) ? secret[SecretPrefix.Length..] : secret);
        var signed = string.Create(CultureInfo.InvariantCulture, $"{messageId}.{timestamp}.{body}");
        return "v1," + Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(signed)));
    }
}
