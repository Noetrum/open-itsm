using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Notifications.Data;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Notifications.Application;

/// <param name="Body">Plain text.</param>
/// <param name="UpdatedAt">When its words last changed, so an app can show it again to someone who hid it.</param>
public sealed record AnnouncementDto(Guid Id, AnnouncementKind Kind, string Title, string? Body, DateTimeOffset ShowFrom, DateTimeOffset? ShowUntil, DateTimeOffset UpdatedAt);

/// <param name="Etag">Send as <c>If-Match</c> to change or delete it.</param>
public sealed record ManagedAnnouncementDto(
    Guid Id, AnnouncementKind Kind, AnnouncementAudience Audience, string Title, string? Body, DateTimeOffset ShowFrom, DateTimeOffset? ShowUntil,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Etag);

/// <param name="Body">Plain text, at most 4,000 characters.</param>
/// <param name="ShowFrom">Now, when left out.</param>
/// <param name="ShowUntil">Left out, it's shown until it's changed or deleted.</param>
public sealed record SaveAnnouncementRequest(
    AnnouncementKind Kind, AnnouncementAudience Audience, string Title, string? Body = null, DateTimeOffset? ShowFrom = null, DateTimeOffset? ShowUntil = null);

public enum AnnouncementErrorKind
{
    Validation,
    NotFound,
    PreconditionRequired,
    PreconditionFailed,
}

public sealed record AnnouncementError(AnnouncementErrorKind Kind, string Message, IReadOnlyDictionary<string, string[]>? Errors = null);

public sealed record AnnouncementResult(ManagedAnnouncementDto? Value, AnnouncementError? Error);

/// <summary>Service announcements: everyone signed in reads the current ones meant for them, and <c>announcements.manage</c> writes them.</summary>
public sealed partial class AnnouncementService(
    NotificationsDbContext db,
    ICurrentCaller currentCaller,
    ICurrentPerson currentPerson,
    TimeProvider timeProvider,
    ILogger<AnnouncementService> logger)
{
    public const int MaxListed = 100;

    /// <summary>What the caller should see now, the most pressing first.</summary>
    public async Task<IReadOnlyList<AnnouncementDto>> ListCurrentAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var current = db.Announcements.AsNoTracking().Where(a => a.ShowFrom <= now && (a.ShowUntil == null || a.ShowUntil > now));
        if (!IsStaff((await currentCaller.GetAsync(cancellationToken)).Permissions))
        {
            current = current.Where(a => a.Audience == AnnouncementAudience.Everyone);
        }

        // By severity in the query itself, so that an outage is never the one cut off.
        return await current
            .OrderByDescending(a => a.Kind == AnnouncementKind.Outage ? 2 : a.Kind == AnnouncementKind.Maintenance ? 1 : 0)
            .ThenByDescending(a => a.ShowFrom).ThenByDescending(a => a.Id)
            .Take(Announcement.MaxCurrent)
            .Select(a => new AnnouncementDto(a.Id, a.Kind, a.Title, a.Body, a.ShowFrom, a.ShowUntil, a.UpdatedAt))
            .ToListAsync(cancellationToken);
    }

    /// <summary>The newest announcements, also those that are over or still to come.</summary>
    public async Task<IReadOnlyList<ManagedAnnouncementDto>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await db.Announcements.AsNoTracking().OrderByDescending(a => a.ShowFrom).ThenByDescending(a => a.Id).Take(MaxListed).ToListAsync(cancellationToken)).Select(ToDto)];

    public async Task<AnnouncementResult> CreateAsync(SaveAnnouncementRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = timeProvider.GetUtcNow();
        if (Check(request, now) is { } error)
        {
            return new(null, error);
        }

        var author = (await currentPerson.GetAsync(cancellationToken))?.Id ?? Guid.Empty;
        var announcement = new Announcement(OrderedIds.Next(now), author, now);
        Write(announcement, request, now);
        db.Announcements.Add(announcement);
        await db.SaveChangesAsync(cancellationToken);
        LogSaved(logger, announcement.Id, announcement.Kind, announcement.Audience);
        return new(ToDto(announcement), null);
    }

    public async Task<AnnouncementResult> UpdateAsync(Guid id, SaveAnnouncementRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (announcement, error) = await FindForWriteAsync(id, ifMatch, cancellationToken);
        var now = timeProvider.GetUtcNow();
        if ((error ?? Check(request, now)) is { } wrong)
        {
            return new(null, wrong);
        }

        Write(announcement!, request, now);
        if (!await TrySaveAsync(cancellationToken))
        {
            return new(null, Changed);
        }

        LogSaved(logger, id, announcement!.Kind, announcement.Audience);
        return new(ToDto(announcement), null);
    }

    public async Task<AnnouncementError?> DeleteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var (announcement, error) = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        db.Announcements.Remove(announcement!);
        if (!await TrySaveAsync(cancellationToken))
        {
            return Changed;
        }

        LogDeleted(logger, id);
        return null;
    }

    /// <summary>Staff see tickets because of their work; everyone else sees only their own.</summary>
    private static bool IsStaff(EffectivePermissions permissions) =>
        permissions.ScopesFor(CorePermissions.WorkItemsRead).Any(s => s != PermissionScope.Own);

    private static AnnouncementError Changed => new(AnnouncementErrorKind.PreconditionFailed, "Someone else changed this announcement. Load it again and retry.");

    private static AnnouncementError? Check(SaveAnnouncementRequest request, DateTimeOffset now)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (!Enum.IsDefined(request.Kind))
        {
            errors["kind"] = ["Choose information, maintenance or outage."];
        }

        if (!Enum.IsDefined(request.Audience))
        {
            errors["audience"] = ["Choose everyone or staff."];
        }

        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > Announcement.TitleMaxLength || request.Title.Any(char.IsControl))
        {
            errors["title"] = [$"A title is required: one line of at most {Announcement.TitleMaxLength} characters."];
        }

        if (request.Body is { } body && (body.Trim().Length > Announcement.BodyMaxLength || body.Contains('\0', StringComparison.Ordinal)))
        {
            errors["body"] = [$"The text can have at most {Announcement.BodyMaxLength} characters, and no null characters."];
        }

        if (request.ShowUntil is { } until && until <= (request.ShowFrom ?? now))
        {
            errors["showUntil"] = ["The end must be after the start."];
        }

        return errors.Count == 0 ? null : new AnnouncementError(AnnouncementErrorKind.Validation, "The announcement isn't valid.", errors);
    }

    private static void Write(Announcement announcement, SaveAnnouncementRequest request, DateTimeOffset now) =>
        announcement.Write(
            request.Kind, request.Audience, request.Title.Trim(), string.IsNullOrWhiteSpace(request.Body) ? null : request.Body.Trim(),
            (request.ShowFrom ?? now).ToUniversalTime(), request.ShowUntil?.ToUniversalTime(), now);

    private async Task<(Announcement? Announcement, AnnouncementError? Error)> FindForWriteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return (null, new(AnnouncementErrorKind.PreconditionRequired, "Send the announcement's etag in If-Match."));
        }

        if (await db.Announcements.SingleOrDefaultAsync(a => a.Id == id, cancellationToken) is not { } announcement)
        {
            return (null, new(AnnouncementErrorKind.NotFound, "This announcement doesn't exist."));
        }

        return EntityTag.TryParse(ifMatch, out var expected) && expected == announcement.Version ? (announcement, null) : (null, Changed);
    }

    private async Task<bool> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    private static ManagedAnnouncementDto ToDto(Announcement a) =>
        new(a.Id, a.Kind, a.Audience, a.Title, a.Body, a.ShowFrom, a.ShowUntil, a.CreatedAt, a.UpdatedAt, EntityTag.Format(a.Version));

    [LoggerMessage(EventId = 8020, Level = LogLevel.Information, Message = "Announcement {AnnouncementId} saved: {Kind} for {Audience}")]
    private static partial void LogSaved(ILogger logger, Guid announcementId, AnnouncementKind kind, AnnouncementAudience audience);

    [LoggerMessage(EventId = 8021, Level = LogLevel.Information, Message = "Announcement {AnnouncementId} deleted")]
    private static partial void LogDeleted(ILogger logger, Guid announcementId);
}
