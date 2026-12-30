using Noetrum.Connectors.Core;
using Noetrum.Connectors.Graph;

namespace Noetrum.Connectors.Entra;

internal sealed class EntraOptions : TenantOptions
{
    /// <summary>Only sync members of this group (object id), including through nested groups. Leaving it deactivates people.</summary>
    public string? GroupId { get; set; }

    public bool IncludeGuests { get; set; }

    internal override bool IsValid() => base.IsValid() && (string.IsNullOrEmpty(GroupId) || Guid.TryParse(GroupId, out _));
}

internal sealed class SyncOptions : ScheduleOptions
{
    /// <summary>
    /// Also sync the members of Noetrum groups that are linked to an Entra group. Off by default because it needs more access:
    /// <c>groups.manage</c> and <c>people.read</c> in Noetrum and <c>GroupMember.Read.All</c> in Graph.
    /// </summary>
    public bool Groups { get; set; }

    /// <summary>
    /// The share of synced people one run may deactivate (or five people, if that's more). Above it nobody is, in case the
    /// directory was misread or the scope was changed by mistake. Raise it for a run that is meant to remove more.
    /// </summary>
    public int MaxDeactivationPercent { get; set; } = 10;

    internal override bool IsValid() => base.IsValid() && MaxDeactivationPercent is >= 0 and <= 100;
}
