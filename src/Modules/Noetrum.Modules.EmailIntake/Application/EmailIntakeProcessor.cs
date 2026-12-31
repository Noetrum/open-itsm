using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.EmailIntake.Data;
using Noetrum.Modules.EmailIntake.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.EmailIntake.Application;

/// <summary>
/// Turns one email into a new work item or a reply, or refuses it. In order: loop guard, sender verification, a
/// single active person with that address, then a reply when the subject names one of their items (and the item
/// isn't closed), or else a new item within the hourly limit. Senders are never told why mail was refused, so
/// intake can't be used to bounce mail at third parties or probe which addresses are known.
/// </summary>
internal sealed partial class EmailIntakeProcessor(
    EmailIntakeDbContext db,
    IContactDirectory contacts,
    IWorkItemIntake workItems,
    IMailboxClient mailboxes,
    IOptionsMonitor<EmailIntakeOptions> options,
    TimeProvider timeProvider,
    ILogger<EmailIntakeProcessor> logger)
{
    private const int TitleMaxLength = 200;
    private const int BodyMaxLength = 32_000;
    private const int MaxFilesPerMessage = 20;

    /// <summary>Processes a message unless it already was. Returns its outcome.</summary>
    public async Task<IntakeOutcome> ProcessAsync(MailboxOptions mailbox, MailboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        ArgumentNullException.ThrowIfNull(message);
        db.ChangeTracker.Clear();

        var key = IntakeRules.MessageKey(message);
        var done = await db.Messages.AsNoTracking()
            .Where(m => m.MailboxKey == mailbox.Key && m.MessageKey == key)
            .Select(m => (IntakeOutcome?)m.Outcome)
            .SingleOrDefaultAsync(cancellationToken);
        if (done is { } previous)
        {
            return previous;
        }

        var (outcome, reason, workItemId, personId) = await DecideAsync(mailbox, message, key, cancellationToken);
        Record(mailbox, message, key, outcome, reason, workItemId, personId);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Another instance recorded it first; creating and replying are idempotent, so nothing was doubled.
            LogRaced(logger, mailbox.Key);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }

        LogProcessed(logger, mailbox.Key, outcome, workItemId, reason);
        return outcome;
    }

    /// <summary>Records a message that kept failing, so it's set aside instead of blocking the mailbox.</summary>
    public async Task RecordFailureAsync(MailboxOptions mailbox, MailboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        ArgumentNullException.ThrowIfNull(message);
        db.ChangeTracker.Clear();
        Record(mailbox, message, IntakeRules.MessageKey(message), IntakeOutcome.Failed, "Processing failed repeatedly; see the logs.", null, null);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            LogRaced(logger, mailbox.Key);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private void Record(MailboxOptions mailbox, MailboxMessage message, string key, IntakeOutcome outcome, string? reason, Guid? workItemId, Guid? personId)
    {
        var now = timeProvider.GetUtcNow();
        var sender = IntakeRules.Sender(message.From)?.Address.ToLowerInvariant();
        db.Messages.Add(new InboundMessage(OrderedIds.Next(now), mailbox.Key, key, sender, personId,
            IntakeRules.Clean(message.Subject, InboundMessage.SubjectMaxLength), outcome,
            reason is null ? null : IntakeRules.Clean(reason, InboundMessage.ReasonMaxLength), workItemId, message.ReceivedAt, now));
    }

    private async Task<(IntakeOutcome, string?, Guid?, Guid?)> DecideAsync(MailboxOptions mailbox, MailboxMessage message, string key, CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        if (IntakeRules.Sender(message.From) is not { } sender)
        {
            return (IntakeOutcome.Rejected, "No usable From address.", null, null);
        }

        var ignored = new HashSet<string>([.. settings.Mailboxes.Select(m => m.Address), .. settings.IgnoreSenders], StringComparer.OrdinalIgnoreCase);
        if (IntakeRules.LoopReason(message, sender, ignored) is { } loop)
        {
            return (IntakeOutcome.Ignored, loop, null, null);
        }

        if (message.TooLarge)
        {
            return (IntakeOutcome.Rejected, "The message is too large to process.", null, null);
        }

        if (!IntakeRules.IsVerified(message, sender, mailbox.SenderVerification ?? settings.SenderVerification))
        {
            return (IntakeOutcome.Rejected, "The receiving mail system didn't verify the sender (DMARC).", null, null);
        }

        if (!settings.AllowedSenderDomains.Contains(sender.Host, StringComparer.OrdinalIgnoreCase))
        {
            return (IntakeOutcome.Rejected, "The sender's domain isn't in AllowedSenderDomains.", null, null);
        }

        var people = await contacts.FindActivePeopleByEmailAsync(sender.Address, cancellationToken);
        if (people.Count != 1)
        {
            return (IntakeOutcome.Rejected, people.Count == 0 ? "No active person has this address." : "More than one person has this address.", null, null);
        }

        if (!people[0].Verified)
        {
            return (IntakeOutcome.Rejected, "The sign-in provider hasn't verified this person's address (see People:TrustUnverifiedEmail).", null, null);
        }

        var person = new IntakeSender(people[0].Id, people[0].Subject, $"email:{mailbox.Key}", key);
        var since = timeProvider.GetUtcNow().AddHours(-1);
        var recent = await db.Messages.AsNoTracking()
            .CountAsync(m => m.PersonId == person.PersonId && m.ProcessedAt >= since && (m.Outcome == IntakeOutcome.Created || m.Outcome == IntakeOutcome.Replied), cancellationToken);
        if (recent >= settings.MaxMessagesPerSenderPerHour)
        {
            return (IntakeOutcome.Ignored, $"The sender already sent {recent} items and replies in the last hour.", null, person.PersonId);
        }

        // A reply to one of their own open items; replies to closed items (or others' items) raise a new item instead.
        if (IntakeRules.ReferencedNumber(message.Subject) is { } number
            && await workItems.FindByNumberAsync(number, cancellationToken) is { } item
            && item.RequesterId == person.PersonId
            && item.StateCategory != nameof(StateCategory.Closed))
        {
            var text = IntakeRules.Clean(IntakeRules.NewText(IntakeRules.Clean(message.Body, 2 * BodyMaxLength, multiline: true)), BodyMaxLength, multiline: true);
            var reply = await workItems.AddReplyAsync(item.Id, person, text, IntakeRules.StableId(message.ReceivedAt, key), cancellationToken);
            return reply.Succeeded
                ? (IntakeOutcome.Replied, await AddFilesAsync(mailbox, message, key, item.Id, person, cancellationToken), item.Id, person.PersonId)
                : (IntakeOutcome.Rejected, $"Reply to {item.Number} refused: {string.Join(" ", reply.Errors)}", item.Id, person.PersonId);
        }

        var title = IntakeRules.Clean(message.Subject, TitleMaxLength).Trim();
        var body = IntakeRules.Clean(message.Body, BodyMaxLength, multiline: true).Trim();
        var created = await workItems.CreateAsync(person, mailbox.DefaultTypeKey, title.Length == 0 ? "(no subject)" : title, body.Length == 0 ? null : body,
            $"email:{mailbox.Key}", key, cancellationToken);
        return created.Succeeded
            ? (IntakeOutcome.Created, await AddFilesAsync(mailbox, message, key, created.WorkItemId!.Value, person, cancellationToken), created.WorkItemId, person.PersonId)
            : (IntakeOutcome.Rejected, $"The item couldn't be raised: {string.Join(" ", created.Errors)}", null, person.PersonId);
    }

    /// <summary>
    /// Keeps the message's files with the item. Returns which weren't kept and why, for the processing log; the message
    /// itself still counts. A mailbox that fails halfway throws, and the next poll adds what's missing.
    /// </summary>
    private async Task<string?> AddFilesAsync(
        MailboxOptions mailbox, MailboxMessage message, string key, Guid itemId, IntakeSender sender, CancellationToken cancellationToken)
    {
        var maxBytes = await workItems.GetMaxFileBytesAsync(cancellationToken);
        if (maxBytes == 0)
        {
            return null;
        }

        var refused = new List<string>();
        var number = 0;
        await foreach (var file in mailboxes.ReadFilesAsync(mailbox, message.ProviderId, maxBytes, cancellationToken))
        {
            if (++number > MaxFilesPerMessage)
            {
                refused.Add($"any after the first {MaxFilesPerMessage}");
                break;
            }

            var id = IntakeRules.StableId(message.ReceivedAt, IntakeRules.FileKey(key, number));
            if (file.Content is null)
            {
                refused.Add($"{file.Name} (too large)");
            }
            else if (await workItems.AddFileAsync(itemId, sender, file.Name, file.Content, id, cancellationToken) is { Succeeded: false } result)
            {
                refused.Add($"{file.Name} ({string.Join(" ", result.Errors)})");
            }
        }

        return refused.Count == 0 ? null : $"Files not kept: {string.Join(", ", refused)}";
    }

    [LoggerMessage(EventId = 11010, Level = LogLevel.Information, Message = "Mailbox {MailboxKey}: message {Outcome} (work item {WorkItemId}) {Reason}")]
    private static partial void LogProcessed(ILogger logger, string mailboxKey, IntakeOutcome outcome, Guid? workItemId, string? reason);

    [LoggerMessage(EventId = 11011, Level = LogLevel.Information, Message = "Mailbox {MailboxKey}: a message was recorded concurrently by another instance")]
    private static partial void LogRaced(ILogger logger, string mailboxKey);
}
