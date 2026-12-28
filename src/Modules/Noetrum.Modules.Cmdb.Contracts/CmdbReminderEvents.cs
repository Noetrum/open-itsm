namespace Noetrum.Modules.Cmdb.Contracts;

/// <summary>Internal events about configuration items that need attention. Never published to integrations: they carry names and recipients.</summary>
public static class CmdbReminderEvents
{
    /// <summary>Items one person or group looks after expire soon, or just did.</summary>
    public const string ItemsExpiring = "cmdb.items_expiring";

    /// <param name="PersonId">Whom to tell; null when it's a group.</param>
    /// <param name="GroupId">The support group to tell; null when it's a person.</param>
    /// <param name="Count">How many dates the reminder is about.</param>
    /// <param name="Dates">The first of them, soonest first.</param>
    public sealed record ItemsExpiringPayload(Guid? PersonId, Guid? GroupId, int Count, IReadOnlyList<ExpiringDate> Dates);

    /// <param name="What">What ends on the date.</param>
    /// <param name="HasPassed">The date had passed when the reminder was sent.</param>
    public sealed record ExpiringDate(Guid ItemId, string ItemName, ExpiryKind What, DateOnly On, bool HasPassed);

    public enum ExpiryKind
    {
        /// <summary>The item itself, such as a certificate.</summary>
        Item = 0,
        Warranty = 1,
        Support = 2,
    }
}
