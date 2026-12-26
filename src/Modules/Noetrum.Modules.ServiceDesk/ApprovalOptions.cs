namespace Noetrum.Modules.ServiceDesk;

/// <summary>Reminders to approvers whose decision has been waiting (section <c>Approvals</c>).</summary>
public sealed class ApprovalOptions
{
    public const string SectionName = "Approvals";

    /// <summary>Whether this process sends reminders. Several instances may; each reminder is claimed by one.</summary>
    public bool RunReminders { get; set; } = true;

    /// <summary>How long a stage waits before its approvers are reminded, and between reminders.</summary>
    public TimeSpan ReminderAfter { get; set; } = TimeSpan.FromHours(24);

    /// <summary>Reminders per stage; 0 turns reminders off.</summary>
    public int MaxReminders { get; set; } = 3;

    public TimeSpan ReminderPollInterval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How long a stage may wait for a decision before the request expires (the change stays unapproved and its
    /// requester is told to ask again). Off when unset. Checked on the reminder poll.
    /// </summary>
    public TimeSpan? ExpireAfter { get; set; }

    internal bool IsValid() =>
        ReminderAfter >= TimeSpan.FromHours(1) && ReminderAfter <= TimeSpan.FromDays(30)
        && MaxReminders is >= 0 and <= 10
        && ReminderPollInterval >= TimeSpan.FromSeconds(5) && ReminderPollInterval <= TimeSpan.FromHours(1)
        && (ExpireAfter is null || (ExpireAfter >= TimeSpan.FromHours(1) && ExpireAfter <= TimeSpan.FromDays(90)));
}
