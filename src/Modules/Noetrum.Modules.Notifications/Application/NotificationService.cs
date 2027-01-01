using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.Notifications.Application.Words;
using Noetrum.Modules.Notifications.Data;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.Persistence;

namespace Noetrum.Modules.Notifications.Application;

/// <param name="WorkItemId">All zeros, with an empty number, when it isn't about a work item (<c>ItemsExpiring</c>).</param>
/// <param name="ConfigurationItemId">The configuration item it's about; null for work items, and when it's about several.</param>
public sealed record NotificationDto(
    Guid Id,
    NotificationKind Kind,
    Guid WorkItemId,
    string WorkItemNumber,
    string Summary,
    string ItemTitle,
    string? Excerpt,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt,
    Guid? ConfigurationItemId);

/// <param name="UnreadCount">All unread notifications, not just this page's.</param>
/// <param name="NextBefore">Pass as <c>before</c> to fetch older notifications; <c>null</c> on the last page.</param>
public sealed record NotificationPage(IReadOnlyList<NotificationDto> Items, Guid? NextBefore, int UnreadCount);

/// <param name="EmailMuted">Kinds you don't want emailed. They still appear in the app.</param>
/// <param name="EmailAvailable">Whether this installation sends email at all.</param>
/// <param name="Language">The language your notifications and emails are written in, such as <c>de</c>; null when none was set, which means English.</param>
public sealed record NotificationPreferencesDto(IReadOnlyList<NotificationKind> EmailMuted, bool EmailAvailable, string? Language);

public sealed record UpdateNotificationPreferencesRequest(IReadOnlyList<NotificationKind>? EmailMuted);

/// <param name="Language"><c>en</c>, <c>es</c>, <c>de</c> or <c>fr</c>.</param>
public sealed record SetNotificationLanguageRequest(string? Language);

/// <summary>The signed-in person's own notifications and settings. Nobody can see or change anyone else's.</summary>
public sealed partial class NotificationService(
    NotificationsDbContext db,
    ICurrentPerson currentPerson,
    IOptionsMonitor<NotificationsOptions> options,
    TimeProvider timeProvider,
    ILogger<NotificationService> logger)
{
    public const int DefaultPageSize = 30;
    public const int MaxPageSize = 100;

    /// <returns>Null when <paramref name="limit"/> is out of range.</returns>
    public async Task<NotificationPage?> ListAsync(bool unreadOnly, Guid? before, int? limit, CancellationToken cancellationToken)
    {
        var take = limit ?? DefaultPageSize;
        if (take is < 1 or > MaxPageSize)
        {
            return null;
        }

        if (await PersonIdAsync(cancellationToken) is not { } me)
        {
            return new NotificationPage([], null, 0);
        }

        var mine = db.Notifications.AsNoTracking().Where(n => n.RecipientId == me);
        var query = unreadOnly ? mine.Where(n => n.ReadAt == null) : mine;
        if (before is { } cursor)
        {
            query = query.Where(n => n.Id.CompareTo(cursor) < 0);
        }

        var page = await query.OrderByDescending(n => n.Id).Take(take + 1)
            .Select(n => new NotificationDto(n.Id, n.Kind, n.WorkItemId, n.WorkItemNumber, n.Summary, n.ItemTitle, n.Excerpt, n.CreatedAt, n.ReadAt, n.ConfigurationItemId))
            .ToListAsync(cancellationToken);
        var unread = await mine.CountAsync(n => n.ReadAt == null, cancellationToken);
        var hasMore = page.Count > take;
        page = [.. page.Take(take)];
        return new NotificationPage(page, hasMore ? page[^1].Id : null, unread);
    }

    /// <returns>False when there's no such notification of yours.</returns>
    public async Task<bool> MarkReadAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await PersonIdAsync(cancellationToken) is not { } me)
        {
            return false;
        }

        var now = timeProvider.GetUtcNow();
        var found = await db.Notifications.Where(n => n.Id == id && n.RecipientId == me).AnyAsync(cancellationToken);
        if (found)
        {
            await db.Notifications.Where(n => n.Id == id && n.RecipientId == me && n.ReadAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), cancellationToken);
        }

        return found;
    }

    public async Task<int> MarkAllReadAsync(CancellationToken cancellationToken)
    {
        if (await PersonIdAsync(cancellationToken) is not { } me)
        {
            return 0;
        }

        var now = timeProvider.GetUtcNow();
        return await db.Notifications.Where(n => n.RecipientId == me && n.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), cancellationToken);
    }

    public async Task<NotificationPreferencesDto> GetPreferencesAsync(CancellationToken cancellationToken)
    {
        var me = await PersonIdAsync(cancellationToken);
        var mine = me is null ? null : await db.Preferences.AsNoTracking().Where(p => p.PersonId == me).Select(p => new { p.MutedEmailKinds, p.Language }).SingleOrDefaultAsync(cancellationToken);
        return new NotificationPreferencesDto(mine?.MutedEmailKinds ?? [], options.CurrentValue.Email.Enabled, mine?.Language);
    }

    /// <returns>Null when the caller has no person record (integrations) or a kind is unknown.</returns>
    public async Task<NotificationPreferencesDto?> UpdatePreferencesAsync(UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var kinds = request.EmailMuted ?? [];
        if (kinds.Any(k => !Enum.IsDefined(k)) || await PersonIdAsync(cancellationToken) is not { } me)
        {
            return null;
        }

        var preference = await ChangeAsync(me, p => p.MuteEmail(kinds), cancellationToken);
        LogPreferencesChanged(logger, me, preference.MutedEmailKinds.Count);
        return ToDto(preference);
    }

    /// <returns>Null when the caller has no person record (integrations) or the language isn't one of ours.</returns>
    public async Task<NotificationPreferencesDto?> SetLanguageAsync(SetNotificationLanguageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!NotificationWords.IsKnown(request.Language) || await PersonIdAsync(cancellationToken) is not { } me)
        {
            return null;
        }

        var preference = await ChangeAsync(me, p => p.UseLanguage(request.Language), cancellationToken);
        LogLanguageChanged(logger, me, request.Language);
        return ToDto(preference);
    }

    private NotificationPreferencesDto ToDto(NotificationPreference preference) =>
        new(preference.MutedEmailKinds, options.CurrentValue.Email.Enabled, preference.Language);

    private async Task<NotificationPreference> ChangeAsync(Guid me, Action<NotificationPreference> change, CancellationToken cancellationToken)
    {
        for (var retried = false; ; retried = true)
        {
            var preference = await db.Preferences.SingleOrDefaultAsync(p => p.PersonId == me, cancellationToken);
            if (preference is null)
            {
                preference = new NotificationPreference(me);
                db.Preferences.Add(preference);
            }

            change(preference);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return preference;
            }
            catch (DbUpdateException ex) when (!retried && ex.IsUniqueViolation())
            {
                // Two tabs opened at once both add the person's first settings; the second changes what the first added.
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task<Guid?> PersonIdAsync(CancellationToken cancellationToken) =>
        await currentPerson.GetAsync(cancellationToken) is { Kind: PersonKind.Person } person ? person.Id : null;

    [LoggerMessage(EventId = 8200, Level = LogLevel.Information, Message = "Person {PersonId} now mutes {Count} email kinds")]
    private static partial void LogPreferencesChanged(ILogger logger, Guid personId, int count);

    [LoggerMessage(EventId = 8201, Level = LogLevel.Information, Message = "Person {PersonId} now gets notifications in {Language}")]
    private static partial void LogLanguageChanged(ILogger logger, Guid personId, string language);
}
