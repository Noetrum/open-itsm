using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace Noetrum.Modules.EmailIntake.Application;

/// <summary>
/// Reads a mailbox over IMAP. Fetching downloads only the headers and the text; files are read when asked for. One connection serves
/// a whole poll (fetching, then marking each message read), so an instance is for one scope and isn't thread-safe.
/// </summary>
internal sealed partial class ImapMailboxClient(IImapConnector connector, TimeProvider timeProvider, ILogger<ImapMailboxClient> logger)
    : IMailboxClient, IAsyncDisposable
{
    /// <summary>Largest text part read, as transferred; messages with more are refused unread.</summary>
    public const int MaxTextBytes = 4 * 1024 * 1024;

    /// <summary>Largest header block read; messages with more are refused.</summary>
    public const int MaxHeaderBytes = 256 * 1024;

    private const int TimeoutMilliseconds = 30_000;

    private ImapClient? _client;
    private IMailFolder? _folder;
    private string? _mailboxKey;

    public async Task<IReadOnlyList<MailboxMessage>> FetchUnreadAsync(MailboxOptions mailbox, int max, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        var folder = await OpenAsync(mailbox, cancellationToken);

        // Ids grow in the order messages arrive, so the lowest are the oldest.
        var unread = await folder.SearchAsync(SearchQuery.NotSeen.And(SearchQuery.NotDeleted), cancellationToken);
        var batch = unread.OrderBy(uid => uid.Id).Take(max).ToList();
        if (batch.Count == 0)
        {
            LogFetched(logger, mailbox.Key, 0);
            return [];
        }

        var summaries = await folder.FetchAsync(batch, MessageSummaryItems.UniqueId | MessageSummaryItems.InternalDate | MessageSummaryItems.BodyStructure, cancellationToken);
        var messages = new List<MailboxMessage>();
        foreach (var summary in summaries.OrderBy(s => s.UniqueId.Id))
        {
            try
            {
                messages.Add(await ReadAsync(mailbox, folder, summary, cancellationToken));
            }
            catch (MessageNotFoundException)
            {
                // Deleted or moved by someone else since the search.
                LogGone(logger, mailbox.Key);
            }
        }

        LogFetched(logger, mailbox.Key, messages.Count);
        return messages;
    }

    public async IAsyncEnumerable<MailboxFile> ReadFilesAsync(
        MailboxOptions mailbox, string providerId, int maxBytes, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        ArgumentNullException.ThrowIfNull(providerId);
        var folder = await OpenAsync(mailbox, cancellationToken);
        var uid = FindUid(mailbox, folder, providerId);
        var summary = (await folder.FetchAsync([uid], MessageSummaryItems.UniqueId | MessageSummaryItems.BodyStructure, cancellationToken)).SingleOrDefault();
        if (summary is null)
        {
            LogGone(logger, mailbox.Key);
            yield break;
        }

        foreach (var part in summary.BodyParts.Where(p => IsFile(summary, p)))
        {
            var name = part.FileName ?? (part is BodyPartMessage message ? $"{message.Envelope?.Subject ?? "message"}.eml" : string.Empty);

            // Base64 makes a file a third larger, plus line breaks; the exact size is only known once it's decoded.
            yield return new MailboxFile(name, part.Octets > maxBytes * 1.4 ? null : await ReadFileAsync(mailbox, folder, uid, part, maxBytes, cancellationToken));
        }
    }

    public async Task MarkReadAsync(MailboxOptions mailbox, string providerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        ArgumentNullException.ThrowIfNull(providerId);
        var folder = await OpenAsync(mailbox, cancellationToken);
        await folder.AddFlagsAsync(FindUid(mailbox, folder, providerId), MessageFlags.Seen, silent: true, cancellationToken);
    }

    /// <summary>The message's number in the folder as it is now.</summary>
    private static UniqueId FindUid(MailboxOptions mailbox, IMailFolder folder, string providerId)
    {
        var separator = providerId.LastIndexOf('/') + 1;

        // After a reconnect the server may have renumbered the folder; the same number could be another message.
        if (providerId[..separator] != IdPrefix(mailbox, folder)
            || !uint.TryParse(providerId.AsSpan(separator), NumberStyles.None, CultureInfo.InvariantCulture, out var uid))
        {
            throw new InvalidOperationException($"The IMAP server renumbered the messages of mailbox '{mailbox.Key}' while it was being read.");
        }

        return new UniqueId(folder.UidValidity, uid);
    }

    /// <summary>Anything but the text of the message (or its other version, as HTML) and the pictures in its signature.</summary>
    private static bool IsFile(IMessageSummary summary, BodyPartBasic part) =>
        part != summary.TextBody && part != summary.HtmlBody
        && (part.IsAttachment || part.FileName is not null || part is BodyPartMessage)
        && !IntakeRules.IsDecoration(!part.IsAttachment, part.ContentType?.MimeType, part.Octets);

    private async Task<byte[]?> ReadFileAsync(MailboxOptions mailbox, IMailFolder folder, UniqueId uid, BodyPartBasic part, int maxBytes, CancellationToken cancellationToken)
    {
        try
        {
            using var entity = await folder.GetBodyPartAsync(uid, part, cancellationToken);
            using var buffer = new MemoryStream();
            if (entity is MessagePart { Message: { } message })
            {
                await message.WriteToAsync(buffer, cancellationToken);
            }
            else if (entity is MimePart { Content: { } content })
            {
                await content.DecodeToAsync(buffer, cancellationToken);
            }

            return buffer.Length > maxBytes ? null : buffer.ToArray();
        }
        catch (FormatException ex)
        {
            // Kept as an empty file, which is refused, so the log says a file was left out.
            LogMalformed(logger, ex, mailbox.Key);
            return [];
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is null)
        {
            return;
        }

        try
        {
            if (_client.IsConnected)
            {
                // Say goodbye, but don't let a slow server hold up a shutdown.
                using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(5), timeProvider);
                await _client.DisconnectAsync(quit: true, patience.Token);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException or CommandException or ProtocolException)
        {
            // The mail is already dealt with; a connection that ends badly changes nothing.
            LogDisconnectFailed(logger, ex, _mailboxKey);
        }
        finally
        {
            Drop();
        }
    }

    private async Task<IMailFolder> OpenAsync(MailboxOptions mailbox, CancellationToken cancellationToken)
    {
        if (_mailboxKey == mailbox.Key && _client is { IsConnected: true } && _folder is { IsOpen: true } open)
        {
            return open;
        }

        Drop();
        var settings = mailbox.Imap ?? throw new InvalidOperationException($"Mailbox '{mailbox.Key}' has no Imap settings.");
        var client = new ImapClient { Timeout = TimeoutMilliseconds, CheckCertificateRevocation = settings.CheckCertificateRevocation };
        _client = client;
        _mailboxKey = mailbox.Key;
        await connector.ConnectAsync(client, settings, cancellationToken);
        await client.AuthenticateAsync(settings.Username, settings.Password, cancellationToken);

        var folder = settings.Folder.Equals("INBOX", StringComparison.OrdinalIgnoreCase)
            ? client.Inbox ?? throw new InvalidOperationException($"The IMAP server has no inbox for mailbox '{mailbox.Key}'.")
            : await client.GetFolderAsync(settings.Folder, cancellationToken);
        if (await folder.OpenAsync(FolderAccess.ReadWrite, cancellationToken) != FolderAccess.ReadWrite)
        {
            throw new InvalidOperationException($"Mailbox '{mailbox.Key}' is read-only for this account, so messages can't be marked read.");
        }

        if (folder.UidValidity == 0)
        {
            // Without lasting ids, a message can't be told apart from one already processed.
            throw new InvalidOperationException($"The IMAP server gives no lasting message ids for mailbox '{mailbox.Key}'.");
        }

        LogConnected(logger, mailbox.Key);
        _folder = folder;
        return folder;
    }

    private void Drop()
    {
        _client?.Dispose();
        _client = null;
        _folder = null;
        _mailboxKey = null;
    }

    private async Task<MailboxMessage> ReadAsync(MailboxOptions mailbox, IMailFolder folder, IMessageSummary summary, CancellationToken cancellationToken)
    {
        var (headers, headersTooLarge) = await ReadHeadersAsync(mailbox, folder, summary.UniqueId, cancellationToken);
        var part = summary.TextBody ?? summary.HtmlBody;
        var tooLarge = headersTooLarge || part?.Octets > MaxTextBytes;
        if (tooLarge)
        {
            LogTooLarge(logger, mailbox.Key);
        }

        return new MailboxMessage(
            $"{IdPrefix(mailbox, folder)}{summary.UniqueId.Id.ToString(CultureInfo.InvariantCulture)}",
            headers[HeaderId.MessageId],
            Sender(headers),
            headers[HeaderId.Subject] ?? string.Empty,
            tooLarge || part is null ? string.Empty : await ReadTextAsync(mailbox, folder, summary.UniqueId, part, cancellationToken),
            [.. headers.Select(h => KeyValuePair.Create(h.Field, RawValue(h)))],
            summary.InternalDate ?? timeProvider.GetUtcNow(),
            tooLarge);
    }

    private async Task<(HeaderList Headers, bool TooLarge)> ReadHeadersAsync(MailboxOptions mailbox, IMailFolder folder, UniqueId uid, CancellationToken cancellationToken)
    {
        // One byte more than the limit tells a header block that fits from one that was cut off.
        await using var stream = await folder.GetStreamAsync(uid, "HEADER", 0, MaxHeaderBytes + 1, cancellationToken);
        try
        {
            return (await HeaderList.LoadAsync(stream, cancellationToken), stream.Length > MaxHeaderBytes);
        }
        catch (FormatException ex)
        {
            // A block cut off at the limit ends up here too. No headers means no sender, so the message is refused
            // instead of blocking the mailbox.
            LogMalformed(logger, ex, mailbox.Key);
            return (new HeaderList(), stream.Length > MaxHeaderBytes);
        }
    }

    private async Task<string> ReadTextAsync(MailboxOptions mailbox, IMailFolder folder, UniqueId uid, BodyPartText part, CancellationToken cancellationToken)
    {
        try
        {
            using var entity = await folder.GetBodyPartAsync(uid, part, cancellationToken);
            return entity is not TextPart text ? string.Empty
                : text.IsHtml ? HtmlText.Convert(text.Text)
                : text.Text.ReplaceLineEndings("\n");
        }
        catch (FormatException ex)
        {
            LogMalformed(logger, ex, mailbox.Key);
            return string.Empty;
        }
    }

    /// <summary>
    /// The one address in the one From header. With several, mail systems disagree on which was verified, so there's
    /// no sender and the message is refused.
    /// </summary>
    private static string? Sender(HeaderList headers)
    {
        var from = headers.Where(h => h.Id == HeaderId.From).Take(2).ToList();
        return from.Count == 1
            && InternetAddressList.TryParse(from[0].RawValue, out var addresses)
            && addresses is [MailboxAddress sender]
                ? sender.Address
                : null;
    }

    /// <summary>
    /// The value as it was sent, on one line. Encoded words (<c>=?utf-8?q?…?=</c>) stay encoded: decoding them would let
    /// text the sender chose, repeated in Authentication-Results, turn into a verdict of its own.
    /// </summary>
    private static string RawValue(Header header) =>
        Encoding.Latin1.GetString(header.RawValue).Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal).Trim();

    /// <summary>
    /// What makes a message number lasting: the server may renumber a folder, and then changes its UIDVALIDITY. The
    /// account and folder are included because two folders can have the same UIDVALIDITY.
    /// </summary>
    private static string IdPrefix(MailboxOptions mailbox, IMailFolder folder) =>
        string.Create(CultureInfo.InvariantCulture, $"imap:{mailbox.Imap?.Username}@{mailbox.Imap?.Host}/{folder.FullName}/{folder.UidValidity}/");

    [LoggerMessage(EventId = 11020, Level = LogLevel.Debug, Message = "Connected to the IMAP server of mailbox {MailboxKey}")]
    private static partial void LogConnected(ILogger logger, string mailboxKey);

    [LoggerMessage(EventId = 11021, Level = LogLevel.Debug, Message = "Fetched {Count} unread messages from IMAP mailbox {MailboxKey}")]
    private static partial void LogFetched(ILogger logger, string mailboxKey, int count);

    [LoggerMessage(EventId = 11022, Level = LogLevel.Warning, Message = "A message in mailbox {MailboxKey} is over the size limit; it will be refused unread")]
    private static partial void LogTooLarge(ILogger logger, string mailboxKey);

    [LoggerMessage(EventId = 11023, Level = LogLevel.Debug, Message = "A message in mailbox {MailboxKey} was removed before it could be read")]
    private static partial void LogGone(ILogger logger, string mailboxKey);

    [LoggerMessage(EventId = 11024, Level = LogLevel.Warning, Message = "A message in mailbox {MailboxKey} is malformed; what can't be read is left out")]
    private static partial void LogMalformed(ILogger logger, Exception exception, string mailboxKey);

    [LoggerMessage(EventId = 11025, Level = LogLevel.Debug, Message = "Closing the IMAP connection of mailbox {MailboxKey} failed")]
    private static partial void LogDisconnectFailed(ILogger logger, Exception exception, string? mailboxKey);
}
