namespace Noetrum.Modules.ServiceDesk;

/// <summary>Monitoring alert ingestion (section <c>Alerts</c>).</summary>
public sealed class AlertOptions
{
    public const string SectionName = "Alerts";

    /// <summary>The most <see cref="MaxIncidentsPerHour"/> can be set to, here or in the system settings.</summary>
    public const int HighestMaxIncidentsPerHour = 1000;

    /// <summary>
    /// Incidents one alert may open in an hour. Past it, a flapping alert's new episodes add a note to its latest
    /// incident instead of opening more. 0 turns the limit off. An
    /// administrator can save another limit in the system settings.
    /// </summary>
    public int MaxIncidentsPerHour { get; set; } = 3;

    internal bool IsValid() => MaxIncidentsPerHour is >= 0 and <= HighestMaxIncidentsPerHour;
}
