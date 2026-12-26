namespace Noetrum.Modules.People.Contracts;

/// <param name="Email">Null when the identity provider didn't supply one.</param>
public sealed record ContactInfo(Guid Id, string DisplayName, string? Email, PersonKind Kind, bool IsActive);

/// <summary>An active person found by email address.</summary>
/// <param name="Subject">Their identity-provider subject, which audit entries use to name them.</param>
/// <param name="Verified">
/// The identity provider marked the address verified, or the deployment trusts unverified addresses
/// (<c>People:TrustUnverifiedEmail</c>). Only a verified match may act for the person.
/// </param>
public sealed record EmailMatch(Guid Id, string Subject, string DisplayName, bool Verified);

/// <summary>
/// Contact details and group membership lists for sending notifications. Kept apart from <see cref="IDirectory"/>
/// so only modules that need email addresses depend on them.
/// </summary>
public interface IContactDirectory
{
    Task<IReadOnlyDictionary<Guid, ContactInfo>> GetContactsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Active members of a group, at most <paramref name="limit"/>, by person id.</summary>
    Task<IReadOnlyList<Guid>> GetActiveMemberIdsAsync(Guid groupId, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Active people (never integrations) whose email matches, ignoring case. More than one match means the address
    /// is ambiguous, and callers acting on someone's behalf must refuse it.
    /// </summary>
    Task<IReadOnlyList<EmailMatch>> FindActivePeopleByEmailAsync(string email, CancellationToken cancellationToken);
}
