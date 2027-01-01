using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.Notifications.Application.Words;
using Noetrum.Modules.Notifications.Data;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Notifications.Application;

/// <summary>
/// Stores planned notifications and, when email is configured, queues their emails. The unique (event, recipient,
/// kind) index makes delivering an event twice harmless. Only active people are notified, never integrations.
/// </summary>
internal sealed partial class NotificationDelivery(
    NotificationsDbContext db,
    IContactDirectory contacts,
    IOptionsMonitor<NotificationsOptions> options,
    TimeProvider timeProvider,
    ILogger<NotificationDelivery> logger)
{
    private static readonly TimeSpan RepeatWindow = TimeSpan.FromMinutes(10);

    /// <summary>The group's active members, or none (with a warning) when it's too large to notify one by one.</summary>
    public async Task<IReadOnlyList<Guid>> GroupMembersAsync(Guid groupId, CancellationToken cancellationToken)
    {
        var max = options.CurrentValue.MaxGroupRecipients;
        var members = await contacts.GetActiveMemberIdsAsync(groupId, max + 1, cancellationToken);
        if (members.Count <= max)
        {
            return members;
        }

        LogGroupTooLarge(logger, groupId, max);
        return [];
    }

    /// <param name="actorId">Whose name <paramref name="build"/> gets; "Someone" in the recipient's language when unknown.</param>
    /// <param name="build">Makes one recipient's notification from their language's words, its id, the plan, the actor's name and the time.</param>
    /// <param name="emailText">Longer text for the email; null for the notification's excerpt, if any.</param>
    /// <param name="mergeRepeats">Skip people who got the same words minutes ago and haven't read them, as when several files are added at once.</param>
    public async Task DeliverAsync(
        OutboxMessage message, IReadOnlyList<PlannedNotification> plan, Guid? actorId,
        Func<NotificationWords, Guid, PlannedNotification, string, DateTimeOffset, Notification> build, Func<NotificationWords, string?> emailText, bool mergeRepeats, CancellationToken cancellationToken)
    {
        var planned = plan.ToList();
        if (planned.Count == 0)
        {
            return;
        }

        db.ChangeTracker.Clear();
        var already = (await db.Notifications.AsNoTracking()
            .Where(n => n.SourceEventId == message.Id)
            .Select(n => n.RecipientId)
            .ToListAsync(cancellationToken)).ToHashSet();
        planned.RemoveAll(p => already.Contains(p.RecipientId));

        var people = await contacts.GetContactsAsync([.. planned.Select(p => p.RecipientId), .. actorId is { } a ? [a] : Array.Empty<Guid>()], cancellationToken);
        planned.RemoveAll(p => !people.TryGetValue(p.RecipientId, out var c) || !c.IsActive || c.Kind != PersonKind.Person);
        if (planned.Count == 0)
        {
            return;
        }

        var actorName = actorId is { } actor && people.TryGetValue(actor, out var who) ? who.DisplayName : null;
        var settings = options.CurrentValue.Email;
        var preferences = await PreferencesAsync([.. planned.Select(p => p.RecipientId)], cancellationToken);
        var now = timeProvider.GetUtcNow();
        var repeats = mergeRepeats ? await RecentUnreadAsync([.. planned.Select(p => p.RecipientId)], now, cancellationToken) : [];
        var notified = 0;
        var emails = 0;
        foreach (var recipient in planned)
        {
            var preference = preferences.GetValueOrDefault(recipient.RecipientId);
            var words = NotificationWords.For(preference?.Language);
            var notification = build(words, OrderedIds.Next(now), recipient, actorName ?? words.Someone, now);
            if (repeats.Contains((notification.RecipientId, notification.WorkItemId, notification.Summary)))
            {
                continue;
            }

            db.Notifications.Add(notification);
            notified++;

            if (settings.Enabled && settings.AppBaseUrl is { } baseUrl && people[recipient.RecipientId].Email is { Length: > 0 } address
                && preference?.MutedEmailKinds.Contains(recipient.Kind) != true)
            {
                db.Emails.Add(new EmailMessage(OrderedIds.Next(now), notification.Id, recipient.RecipientId, address,
                    NotificationText.Subject(notification), NotificationText.EmailBody(words, notification, baseUrl, emailText(words) ?? notification.Excerpt), now));
                emails++;
            }
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Another dispatcher handled the same event at the same moment; its notifications stand.
            LogRaced(logger, message.Id);
            return;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }

        LogNotified(logger, message.Id, message.Type, notified, emails);
    }

    private async Task<HashSet<(Guid Recipient, Guid WorkItem, string Summary)>> RecentUnreadAsync(List<Guid> people, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now - RepeatWindow;
        var recent = await db.Notifications.AsNoTracking()
            .Where(n => people.Contains(n.RecipientId) && n.ReadAt == null && n.CreatedAt > since)
            .Select(n => new { n.RecipientId, n.WorkItemId, n.Summary })
            .ToListAsync(cancellationToken);
        return [.. recent.Select(n => (n.RecipientId, n.WorkItemId, n.Summary))];
    }

    private async Task<Dictionary<Guid, NotificationPreference>> PreferencesAsync(List<Guid> people, CancellationToken cancellationToken) =>
        await db.Preferences.AsNoTracking()
            .Where(p => people.Contains(p.PersonId))
            .ToDictionaryAsync(p => p.PersonId, cancellationToken);

    [LoggerMessage(EventId = 8000, Level = LogLevel.Information, Message = "Event {EventId} ({EventType}) notified {Count} people and queued {Emails} emails")]
    private static partial void LogNotified(ILogger logger, Guid eventId, string eventType, int count, int emails);

    [LoggerMessage(EventId = 8002, Level = LogLevel.Warning, Message = "Group {GroupId} has more than {Max} active members, so its members weren't notified individually")]
    private static partial void LogGroupTooLarge(ILogger logger, Guid groupId, int max);

    [LoggerMessage(EventId = 8003, Level = LogLevel.Information, Message = "Event {EventId} was notified concurrently by another dispatcher")]
    private static partial void LogRaced(ILogger logger, Guid eventId);
}
