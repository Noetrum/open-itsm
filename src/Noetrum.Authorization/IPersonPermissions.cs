namespace Noetrum.Authorization;

/// <param name="GroupIds">Groups in the directory that the person belongs to.</param>
public sealed record PersonAccess(IReadOnlySet<Guid> GroupIds, EffectivePermissions Permissions);

/// <summary>
/// What people may do when they aren't the ones calling, for background work that must not tell someone about a
/// record they can't open. For the current request, use <see cref="ICurrentCaller"/>.
/// </summary>
/// <remarks>
/// Role assignments and configuration are read as they are now; identity provider groups are those of the person's last
/// sign-in, as with group memberships. Inactive and unknown people, and integrations, are left out: they may do nothing.
/// </remarks>
public interface IPersonPermissions
{
    Task<IReadOnlyDictionary<Guid, PersonAccess>> GetAsync(IReadOnlyCollection<Guid> personIds, CancellationToken cancellationToken);
}
