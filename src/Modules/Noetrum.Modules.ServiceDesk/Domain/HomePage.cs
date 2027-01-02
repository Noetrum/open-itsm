namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>
/// The dashboard a person chose to open Noetrum with; without a row, it opens with the usual start page. It gives no
/// access: opening the dashboard checks that as always.
/// </summary>
public sealed class HomePage(Guid personId)
{
    public Guid PersonId { get; private init; } = personId;

    /// <summary>Null for the built-in dashboard.</summary>
    public Guid? DashboardId { get; private set; }

    public void Use(Guid? dashboardId) => DashboardId = dashboardId;
}
