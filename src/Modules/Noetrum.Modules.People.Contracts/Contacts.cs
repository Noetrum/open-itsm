namespace Noetrum.Modules.People.Contracts;

/// <param name="Email">Null when the identity provider didn't supply one.</param>
public sealed record ContactInfo(Guid Id, string DisplayName, string? Email, PersonKind Kind, bool IsActive);

/// <summary>
/// Contact details and group membership lists for sending notifications. Kept apart from <see cref="IDirectory"/>
/// so only modules that need email addresses depend on them.
/// </summary>
public interface IContactDirectory
{
    Task<IReadOnlyDictionary<Guid, ContactInfo>> GetContactsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Active members of a group, at most <paramref name="limit"/>, by person id.</summary>
    Task<IReadOnlyList<Guid>> GetActiveMemberIdsAsync(Guid groupId, int limit, CancellationToken cancellationToken);
}
