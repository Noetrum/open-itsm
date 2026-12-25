using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Notifications.Domain;

/// <summary>A person's notification settings. Without a row, every kind is emailed (when email is configured).</summary>
[Audited("notifications.preference")]
public sealed class NotificationPreference(Guid personId)
{
    public Guid PersonId { get; private init; } = personId;

    /// <summary>Kinds the person doesn't want emailed; they still appear in the app.</summary>
    public List<NotificationKind> MutedEmailKinds { get; private set; } = [];

    public void MuteEmail(IEnumerable<NotificationKind> kinds) => MutedEmailKinds = [.. kinds.Distinct().Order()];
}
