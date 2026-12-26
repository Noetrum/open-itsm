namespace Noetrum.Modules.ServiceDesk;

/// <summary>Monitoring alert ingestion (section <c>Alerts</c>).</summary>
public sealed class AlertOptions
{
    public const string SectionName = "Alerts";

    /// <summary>
    /// Incidents one alert may open in an hour. Past it, a flapping alert's new episodes add a note to its latest
    /// incident instead of opening more. 0 turns the limit off.
    /// </summary>
    public int MaxIncidentsPerHour { get; set; } = 3;

    internal bool IsValid() => MaxIncidentsPerHour is >= 0 and <= 1000;
}
