using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// Encrypts webhook signing secrets for storage with AES-256-GCM, under a key that lives outside the database.
/// Stored form: <c>enc1:&lt;key id&gt;:&lt;base64 of nonce, tag and ciphertext&gt;</c>. The webhook's id is authenticated
/// along with the secret, so a stored value can't be moved to another webhook.
/// </summary>
public sealed class WebhookSecretProtector(IOptionsMonitor<IntegrationsOptions> options)
{
    public const int KeyBytes = 32;
    private const string Marker = "enc1:";
    private const int KeyIdLength = 8;
    private static readonly int NonceBytes = AesGcm.NonceByteSizes.MaxSize;
    private static readonly int TagBytes = AesGcm.TagByteSizes.MaxSize;

    /// <summary>False until an operator sets a key. Secrets are then neither created nor replaced.</summary>
    public bool HasKey => !string.IsNullOrEmpty(options.CurrentValue.Webhooks.SecretKey);

    public string Protect(Guid webhookId, string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);
        var key = CurrentKey();
        var plaintext = Encoding.UTF8.GetBytes(secret);
        var sealedBytes = new byte[NonceBytes + TagBytes + plaintext.Length];
        var nonce = sealedBytes.AsSpan(0, NonceBytes);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(key, TagBytes);
        aes.Encrypt(nonce, plaintext, sealedBytes.AsSpan(NonceBytes + TagBytes), sealedBytes.AsSpan(NonceBytes, TagBytes), webhookId.ToByteArray());
        return $"{Marker}{KeyId(key)}:{Convert.ToBase64String(sealedBytes)}";
    }

    /// <summary>The secret to sign with. Values from before encryption was set up are returned as they are.</summary>
    /// <exception cref="CryptographicException">No configured key opens the value, or it was changed or moved.</exception>
    public string Unprotect(Guid webhookId, string stored)
    {
        ArgumentException.ThrowIfNullOrEmpty(stored);
        if (stored.StartsWith(WebhookSignatures.SecretPrefix, StringComparison.Ordinal))
        {
            return stored;
        }

        var payloadStart = Marker.Length + KeyIdLength + 1;
        if (!stored.StartsWith(Marker, StringComparison.Ordinal) || stored.Length <= payloadStart || stored[payloadStart - 1] != ':')
        {
            throw new CryptographicException("The stored webhook secret has an unknown format.");
        }

        var keyId = stored.Substring(Marker.Length, KeyIdLength);
        var key = ConfiguredKeys().FirstOrDefault(k => KeyId(k) == keyId)
            ?? throw new CryptographicException($"No configured webhook secret key has the id {keyId}.");

        var sealedBytes = new byte[stored.Length];
        if (!Convert.TryFromBase64Chars(stored.AsSpan(payloadStart), sealedBytes, out var length) || length <= NonceBytes + TagBytes)
        {
            throw new CryptographicException("The stored webhook secret is damaged.");
        }

        var plaintext = new byte[length - NonceBytes - TagBytes];
        using var aes = new AesGcm(key, TagBytes);
        aes.Decrypt(
            sealedBytes.AsSpan(0, NonceBytes),
            sealedBytes.AsSpan(NonceBytes + TagBytes, plaintext.Length),
            sealedBytes.AsSpan(NonceBytes, TagBytes),
            plaintext,
            webhookId.ToByteArray());
        return Encoding.UTF8.GetString(plaintext);
    }

    /// <summary>Whether a stored value is already encrypted with the current key, rather than plain or under a previous one.</summary>
    public bool IsCurrent(string stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        return stored.StartsWith($"{Marker}{KeyId(CurrentKey())}:", StringComparison.Ordinal);
    }

    internal static bool IsValidKey(string? key)
    {
        var bytes = new byte[KeyBytes + 1];
        return key is not null && Convert.TryFromBase64String(key, bytes, out var length) && length == KeyBytes;
    }

    private byte[] CurrentKey() => HasKey
        ? Convert.FromBase64String(options.CurrentValue.Webhooks.SecretKey!)
        : throw new InvalidOperationException("Integrations:Webhooks:SecretKey isn't set.");

    private IEnumerable<byte[]> ConfiguredKeys()
    {
        var settings = options.CurrentValue.Webhooks;
        return (HasKey ? [settings.SecretKey!, .. settings.PreviousSecretKeys] : settings.PreviousSecretKeys).Select(Convert.FromBase64String);
    }

    /// <summary>Tells keys apart. The key is random, so part of its hash reveals nothing useful about it.</summary>
    private static string KeyId(byte[] key) => Convert.ToHexStringLower(SHA256.HashData(key).AsSpan(0, KeyIdLength / 2));
}
