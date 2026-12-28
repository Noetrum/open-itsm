namespace Noetrum.Modules.Cmdb.Domain;

/// <summary>How far along a date's reminders are. Each stage is sent once.</summary>
public enum ExpiryStage
{
    /// <summary>The date came within the reminder period.</summary>
    Upcoming = 0,

    /// <summary>The date is at most a week away.</summary>
    Imminent = 1,

    /// <summary>The date has passed.</summary>
    Passed = 2,
}

/// <summary>The last reminder sent about one of an item's dates. A renewed item has another date, so its reminders start again.</summary>
public sealed class ExpiryReminder(Guid itemId, string field)
{
    public Guid ItemId { get; private init; } = itemId;

    /// <summary>The extension field holding the date.</summary>
    public string Field { get; private init; } = field;

    public DateOnly ExpiresOn { get; private set; }

    public ExpiryStage Stage { get; private set; }

    public DateTimeOffset SentAt { get; private set; }

    public bool Covers(DateOnly expiresOn, ExpiryStage stage) => ExpiresOn == expiresOn && Stage >= stage;

    public void Sent(DateOnly expiresOn, ExpiryStage stage, DateTimeOffset at) => (ExpiresOn, Stage, SentAt) = (expiresOn, stage, at);
}
