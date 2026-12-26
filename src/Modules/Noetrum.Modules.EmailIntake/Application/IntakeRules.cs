using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Noetrum.Modules.EmailIntake.Application;

/// <summary>The decisions email intake makes about a message. Pure, so each rule is easy to read and test.</summary>
internal static partial class IntakeRules
{
    private static readonly string[] BulkPrecedence = ["bulk", "junk", "list", "auto_reply"];
    private static readonly string[] BounceSenders = ["mailer-daemon", "postmaster"];

    /// <summary>The sender's address, or null when the From value isn't a single usable address.</summary>
    public static MailAddress? Sender(string? from) =>
        !string.IsNullOrWhiteSpace(from) && MailAddress.TryCreate(from.Trim(), out var address) && address.Address.Length <= 320 ? address : null;

    /// <summary>Why a message must not be acted on to avoid mail loops and floods, or null when it may be.</summary>
    public static string? LoopReason(MailboxMessage message, MailAddress sender, IReadOnlySet<string> ignoredAddresses)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(sender);

        if (ignoredAddresses.Contains(sender.Address))
        {
            return "Sent from an address intake ignores (a mailbox or the notification sender).";
        }

        if (BounceSenders.Contains(sender.User, StringComparer.OrdinalIgnoreCase) || Header(message, "Return-Path")?.Trim() == "<>")
        {
            return "A bounce or delivery report.";
        }

        if (Header(message, "Auto-Submitted") is { } autoSubmitted && !autoSubmitted.Trim().StartsWith("no", StringComparison.OrdinalIgnoreCase))
        {
            return "Sent automatically (Auto-Submitted).";
        }

        if (Header(message, "X-Autoreply") is not null || Header(message, "X-Autorespond") is not null)
        {
            return "An automatic reply.";
        }

        if (Header(message, "Precedence") is { } precedence && BulkPrecedence.Contains(precedence.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            return "Bulk or list mail (Precedence).";
        }

        return Header(message, "List-Id") is not null || Header(message, "List-Unsubscribe") is not null ? "Mailing list mail." : null;
    }

    /// <summary>
    /// Whether the receiving mail system vouches that the message really comes from <paramref name="sender"/>'s
    /// domain (see <see cref="SenderVerificationOptions"/>). Anything unclear counts as unverified.
    /// </summary>
    public static bool IsVerified(MailboxMessage message, MailAddress sender, SenderVerificationOptions options)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(options);

        if (options.AllowUnverifiedSenders)
        {
            return true;
        }

        if (options.TrustExchangeInternal && string.Equals(Header(message, "X-MS-Exchange-Organization-AuthAs")?.Trim(), "Internal", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var results = message.Headers.Where(h => h.Key.Equals("Authentication-Results", StringComparison.OrdinalIgnoreCase)).Select(h => h.Value);
        var trusted = string.IsNullOrWhiteSpace(options.AuthServId)
            ? results.FirstOrDefault()
            : results.FirstOrDefault(v => string.Equals(AuthServId(v), options.AuthServId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (trusted is null)
        {
            return false;
        }

        // The verdict must be about the sender's own domain, not some other domain in the message.
        var fromDomain = HeaderFromPattern().Match(trusted);
        if (!fromDomain.Success || !string.Equals(fromDomain.Groups[1].Value.TrimEnd('.'), sender.Host, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return DmarcPassPattern().IsMatch(trusted) || (options.AcceptCompositeAuthPass && CompAuthPassPattern().IsMatch(trusted));
    }

    /// <summary>The item number in a subject such as "RE: [INC000123] VPN drops", or null.</summary>
    public static string? ReferencedNumber(string subject) =>
        SubjectTokenPattern().Match(subject ?? string.Empty) is { Success: true } match ? match.Groups[1].Value : null;

    /// <summary>A reply's new text, without the quoted conversation below it. Falls back to the whole body.</summary>
    public static string NewText(string body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var text = body.Replace("\r\n", "\n", StringComparison.Ordinal);
        var cut = QuoteStartPattern().Match(text);
        var fresh = (cut.Success ? text[..cut.Index] : text).TrimEnd();

        // Drop trailing "> quoted" lines some clients leave without a header.
        var lines = fresh.Split('\n').ToList();
        while (lines.Count > 0 && lines[^1].TrimStart().StartsWith('>'))
        {
            lines.RemoveAt(lines.Count - 1);
        }

        var result = string.Join('\n', lines).Trim();
        return result.Length > 0 ? result : body.Trim();
    }

    /// <summary>A stable key for the message: SHA-256 of its Message-ID, or of the mailbox's id when it has none.</summary>
    public static string MessageKey(MailboxMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var source = string.IsNullOrWhiteSpace(message.InternetMessageId) ? $"provider:{message.ProviderId}" : message.InternetMessageId.Trim();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
    }

    /// <summary>
    /// A UUIDv7 for things made from the message (such as a reply's note): time-ordered by when it arrived, and the
    /// same on every retry because its random part comes from the message key.
    /// </summary>
    public static Guid StableId(DateTimeOffset receivedAt, string messageKey)
    {
        Span<byte> bytes = stackalloc byte[16];
        Guid.CreateVersion7(receivedAt).TryWriteBytes(bytes, bigEndian: true, out _);
        var hash = Convert.FromHexString(messageKey);

        // Keep the timestamp and version (bytes 0-7) and the variant bits; the rest comes from the key.
        bytes[6] = (byte)((bytes[6] & 0xF0) | (hash[0] & 0x0F));
        bytes[7] = hash[1];
        bytes[8] = (byte)(0x80 | (hash[2] & 0x3F));
        hash.AsSpan(3, 7).CopyTo(bytes[9..]);
        return new Guid(bytes, bigEndian: true);
    }

    private static string? Header(MailboxMessage message, string name) =>
        message.Headers.FirstOrDefault(h => h.Key.Equals(name, StringComparison.OrdinalIgnoreCase)) is { Key: not null } h ? h.Value : null;

    /// <summary>RFC 8601: the authserv-id is the first token, before the first ';'. Exchange Online writes none.</summary>
    private static string? AuthServId(string value)
    {
        var first = value.Split(';', 2)[0].Trim();
        var token = first.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return token is null || token.Contains('=', StringComparison.Ordinal) ? null : token;
    }

    [GeneratedRegex(@"\bdmarc\s*=\s*pass\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DmarcPassPattern();

    [GeneratedRegex(@"\bcompauth\s*=\s*pass\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CompAuthPassPattern();

    [GeneratedRegex(@"\bheader\.from\s*=\s*([^\s;()]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeaderFromPattern();

    [GeneratedRegex(@"\[([A-Za-z]{2,10}\d{1,18})\]", RegexOptions.CultureInvariant)]
    private static partial Regex SubjectTokenPattern();

    [GeneratedRegex(@"^(?:-{2,}\s*Original Message\s*-{2,}|_{10,}|On .{1,300}wrote:|From:.*\n(?:Sent|Date):)", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuoteStartPattern();
}
