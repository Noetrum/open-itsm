using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.EmailIntake.Data;
using Noetrum.Modules.EmailIntake.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Npgsql;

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
    IOptionsMonitor<EmailIntakeOptions> options,
    TimeProvider timeProvider,
    ILogger<EmailIntakeProcessor> logger)
{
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

        var (outcome, reason, workItemId) = await DecideAsync(mailbox, message, key, cancellationToken);
        var sender = IntakeRules.Sender(message.From)?.Address;
        db.Messages.Add(new InboundMessage(Guid.CreateVersion7(timeProvider.GetUtcNow()), mailbox.Key, key, sender,
            Truncate(message.Subject, InboundMessage.SubjectMaxLength), outcome, reason is null ? null : Truncate(reason, InboundMessage.ReasonMaxLength),
            workItemId, message.ReceivedAt, timeProvider.GetUtcNow()));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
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

    private async Task<(IntakeOutcome, string?, Guid?)> DecideAsync(MailboxOptions mailbox, MailboxMessage message, string key, CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        if (IntakeRules.Sender(message.From) is not { } sender)
        {
            return (IntakeOutcome.Rejected, "No usable From address.", null);
        }

        var ignored = new HashSet<string>([.. settings.Mailboxes.Select(m => m.Address), .. settings.IgnoreSenders], StringComparer.OrdinalIgnoreCase);
        if (IntakeRules.LoopReason(message, sender, ignored) is { } loop)
        {
            return (IntakeOutcome.Ignored, loop, null);
        }

        if (!IntakeRules.IsVerified(message, sender, settings.SenderVerification))
        {
            return (IntakeOutcome.Rejected, "The receiving mail system didn't verify the sender (DMARC).", null);
        }

        var people = await contacts.FindActivePeopleByEmailAsync(sender.Address, cancellationToken);
        if (people.Count != 1)
        {
            return (IntakeOutcome.Rejected, people.Count == 0 ? "No active person has this address." : "More than one person has this address.", null);
        }

        var person = new IntakeSender(people[0].Id, people[0].Subject);
        if (IntakeRules.ReferencedNumber(message.Subject) is { } number
            && await workItems.FindByNumberAsync(number, cancellationToken) is { } item
            && item.RequesterId == person.PersonId)
        {
            var reply = await workItems.AddReplyAsync(item.Id, person, Truncate(IntakeRules.NewText(message.Body), 32_000), IntakeRules.StableId(message.ReceivedAt, key), cancellationToken);
            return reply.Succeeded
                ? (IntakeOutcome.Replied, null, item.Id)
                : (IntakeOutcome.Rejected, $"Reply to {item.Number} refused: {string.Join(" ", reply.Errors)}", item.Id);
        }

        var since = timeProvider.GetUtcNow().AddHours(-1);
        var recent = await db.Messages.AsNoTracking()
            .CountAsync(m => m.Sender == sender.Address && m.ProcessedAt >= since && m.Outcome == IntakeOutcome.Created, cancellationToken);
        if (recent >= settings.MaxItemsPerSenderPerHour)
        {
            return (IntakeOutcome.Ignored, $"The sender already raised {recent} items in the last hour.", null);
        }

        var title = string.IsNullOrWhiteSpace(message.Subject) ? "(no subject)" : message.Subject.Trim();
        var body = message.Body.Trim();
        var created = await workItems.CreateAsync(person, mailbox.DefaultTypeKey, Truncate(title, 200), body.Length == 0 ? null : Truncate(body, 32_000),
            $"email:{mailbox.Key}", key, cancellationToken);
        return created.Succeeded
            ? (IntakeOutcome.Created, null, created.WorkItemId)
            : (IntakeOutcome.Rejected, $"The item couldn't be raised: {string.Join(" ", created.Errors)}", null);
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : string.Concat(text.AsSpan(0, max - 1), "…");

    [LoggerMessage(EventId = 9010, Level = LogLevel.Information, Message = "Mailbox {MailboxKey}: message {Outcome} (work item {WorkItemId}) {Reason}")]
    private static partial void LogProcessed(ILogger logger, string mailboxKey, IntakeOutcome outcome, Guid? workItemId, string? reason);

    [LoggerMessage(EventId = 9011, Level = LogLevel.Information, Message = "Mailbox {MailboxKey}: a message was recorded concurrently by another instance")]
    private static partial void LogRaced(ILogger logger, string mailboxKey);
}
