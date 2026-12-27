using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.People.Domain;

/// <summary>
/// A team defined in the app (e.g. a support group work is assigned to). When linked to an identity
/// provider group through <see cref="ExternalId"/>, membership follows the token's group claims.
/// </summary>
[Audited("people.group")]
public sealed class Group
{
    public const int KeyMaxLength = 63;
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 1000;
    public const int ExternalIdMaxLength = 255;

    public Group(Guid id, string key, string name, string? description, string? externalId, DateTimeOffset createdAt)
    {
        Id = id;
        Key = key;
        Name = name;
        Description = description;
        ExternalId = externalId;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private init; }

    public string Key { get; private init; }

    public string Name { get; private set; }

    public string? Description { get; private set; }

    /// <summary>The identity provider group id as it appears in the groups claim; <c>null</c> for app-managed membership only.</summary>
    public string? ExternalId { get; private set; }

    /// <summary>
    /// Client id of the integration that syncs this group's members from a directory; null when token claims do.
    /// While that integration is enabled, sign-ins leave the membership alone.
    /// </summary>
    public string? DirectorySource { get; private set; }

    public DateTimeOffset CreatedAt { get; private init; }

    public void ManageFromDirectory(string source) => DirectorySource = source;
}

public enum MembershipSource
{
    /// <summary>Added by an administrator; never removed by synchronization.</summary>
    Manual = 0,

    /// <summary>From the identity provider's group, through the token's group claims or a directory sync.</summary>
    IdentityProvider = 1,
}

[Audited("people.membership")]
public sealed class GroupMembership
{
    public GroupMembership(Guid id, Guid groupId, Guid personId, MembershipSource source, DateTimeOffset addedAt)
    {
        Id = id;
        GroupId = groupId;
        PersonId = personId;
        Source = source;
        AddedAt = addedAt;
    }

    public Guid Id { get; private init; }

    public Guid GroupId { get; private init; }

    public Guid PersonId { get; private init; }

    public MembershipSource Source { get; private set; }

    public DateTimeOffset AddedAt { get; private init; }

    /// <summary>An administrator adding someone already synced from the IdP makes the membership permanent.</summary>
    public void MakeManual() => Source = MembershipSource.Manual;
}
