using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// API key format: <c>nk_&lt;prefix&gt;_&lt;secret&gt;</c>, or <c>na_</c> for a device agent's key. The prefix (12 hex characters) is public and finds the
/// key; the secret is 32 random bytes, base64url. Only SHA-256 of the secret is stored: the secret has 256 bits
/// of entropy, so a fast hash is enough (a slow password hash protects guessable secrets, which these aren't).
/// </summary>
public static class ApiKeySecrets
{
    public const string Marker = "nk_";
    public const string AgentMarker = "na_";
    public const int PrefixLength = 12;
    private const int SecretBytes = 32;

    // Marker (both kinds are as long) + prefix + "_" + 43 base64url characters.
    private const int KeyLength = 3 + PrefixLength + 1 + 43;

    public static (string Key, string Prefix, byte[] SecretHash) Generate(string marker = Marker)
    {
        var prefix = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(PrefixLength / 2));
        var secret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(SecretBytes));
        return ($"{marker}{prefix}_{secret}", prefix, Hash(secret));
    }

    /// <summary>True for text that claims to be a key of either kind.</summary>
    public static bool HasMarker(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.StartsWith(Marker, StringComparison.Ordinal) || text.StartsWith(AgentMarker, StringComparison.Ordinal);
    }

    /// <summary>Splits a presented key; false for anything that isn't shaped like a Noetrum key.</summary>
    public static bool TryParse(string? key, out string prefix, out string secret)
    {
        prefix = secret = string.Empty;
        if (key is null || key.Length != KeyLength || !HasMarker(key) || key[Marker.Length + PrefixLength] != '_')
        {
            return false;
        }

        var candidatePrefix = key.Substring(Marker.Length, PrefixLength);
        if (!candidatePrefix.All(char.IsAsciiHexDigitLower))
        {
            return false;
        }

        prefix = candidatePrefix;
        secret = key[(Marker.Length + PrefixLength + 1)..];
        return true;
    }

    public static byte[] Hash(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret));

    /// <summary>Constant-time comparison, so response timing doesn't reveal how much of a secret matched.</summary>
    public static bool Matches(string secret, byte[] storedHash) => CryptographicOperations.FixedTimeEquals(Hash(secret), storedHash);
}
