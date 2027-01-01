namespace Noetrum.Modules.ServiceDesk;

/// <summary>Creating tickets on their schedule (section <c>RecurringTickets</c>).</summary>
public sealed class RecurringTicketOptions
{
    public const string SectionName = "RecurringTickets";

    /// <summary>Whether this process creates them. Several instances may; each ticket is created by one.</summary>
    public bool RunScheduler { get; set; } = true;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMinutes(1);

    internal bool IsValid() => PollInterval >= TimeSpan.FromSeconds(5) && PollInterval <= TimeSpan.FromHours(1);
}
