namespace Noetrum.Connectors.Graph;

/// <summary>When a connector runs. Each connector adds its own settings to the section.</summary>
internal abstract class ScheduleOptions
{
    public const string SectionName = "Sync";

    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);

    internal virtual bool IsValid() => Interval >= TimeSpan.FromMinutes(5) && Interval <= TimeSpan.FromDays(1);
}
