using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Notifications.Domain;

/// <summary>What an announcement is about, which decides how much it stands out. May gain values.</summary>
public enum AnnouncementKind
{
    Information = 0,
    Maintenance = 1,
    Outage = 2,
}

public enum AnnouncementAudience
{
    /// <summary>Everyone who can sign in.</summary>
    Everyone = 0,

    /// <summary>People who work on tickets, not those who only raise their own.</summary>
    Staff = 1,
}

/// <summary>Something everyone should know, such as an outage, shown at the top of every page while it lasts. Plain text.</summary>
[Audited("notifications.announcement")]
public sealed class Announcement(Guid id, Guid createdById, DateTimeOffset createdAt)
{
    public const int TitleMaxLength = 200;
    public const int BodyMaxLength = 4_000;

    /// <summary>Shown at the same time: past a few, nobody reads any of them.</summary>
    public const int MaxCurrent = 20;

    public Guid Id { get; private init; } = id;

    public AnnouncementKind Kind { get; private set; }

    public AnnouncementAudience Audience { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string? Body { get; private set; }

    public DateTimeOffset ShowFrom { get; private set; }

    /// <summary>Null to show it until someone ends it.</summary>
    public DateTimeOffset? ShowUntil { get; private set; }

    public Guid CreatedById { get; private init; } = createdById;

    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; } = createdAt;

    [AuditIgnore]
    public ulong Version { get; private set; }

    public void Write(AnnouncementKind kind, AnnouncementAudience audience, string title, string? body, DateTimeOffset showFrom, DateTimeOffset? showUntil, DateTimeOffset now)
    {
        Kind = kind;
        Audience = audience;
        Title = title;
        Body = body;
        ShowFrom = showFrom;
        ShowUntil = showUntil;
        UpdatedAt = now;
    }
}
