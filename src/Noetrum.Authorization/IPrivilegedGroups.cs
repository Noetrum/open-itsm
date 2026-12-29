namespace Noetrum.Authorization;

/// <summary>
/// Which groups pass on a privileged role. Adding someone to such a group is assigning them that role, so it needs
/// the same permission.
/// </summary>
public interface IPrivilegedGroups
{
    /// <summary>True when the group has an unexpired assignment of a privileged role, or of one that no longer exists.</summary>
    Task<bool> HoldsPrivilegedRoleAsync(Guid groupId, CancellationToken cancellationToken);
}
