namespace Noetrum.Modules.People.Contracts;

public enum PersonKind
{
    /// <summary>A human signing in through the identity provider.</summary>
    Person = 0,

    /// <summary>An integration signing in with client credentials.</summary>
    Service = 1,
}

public sealed record PersonInfo(Guid Id, string DisplayName, PersonKind Kind, bool IsActive);

public sealed record GroupInfo(Guid Id, string Key, string Name);

/// <summary>The signed-in caller's person record and the groups they belong to, as stored in the directory.</summary>
public sealed record CurrentPerson(Guid Id, PersonKind Kind, IReadOnlySet<Guid> GroupIds);

/// <summary>
/// Resolves the signed-in caller to a person, creating the record on first sign-in. Returns <c>null</c>
/// for anonymous callers and tokens without a subject.
/// </summary>
public interface ICurrentPerson
{
    ValueTask<CurrentPerson?> GetAsync(CancellationToken cancellationToken);
}

/// <summary>Read access to people, groups and memberships for other modules.</summary>
public interface IDirectory
{
    Task<IReadOnlyDictionary<Guid, PersonInfo>> GetPeopleAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, GroupInfo>> GetGroupsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// Ids of the people whose display name contains each name, whatever its case, for narrowing a list the caller may read. When more than
    /// <see cref="MaxNameMatches"/> match, one more than that is returned, so the caller can tell the list is cut short and refuse it.
    /// Each name is a query of its own, so limit how many there can be. Not a way to look people up: names alone don't say who may see whom.
    /// </summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<Guid>>> FindPeopleByNameAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken);

    /// <summary>The same for groups, by name or key.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<Guid>>> FindGroupsByNameAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken);

    const int MaxNameMatches = 1000;

    /// <summary>The group with this key, or null.</summary>
    Task<GroupInfo?> FindGroupByKeyAsync(string key, CancellationToken cancellationToken);

    Task<bool> IsMemberAsync(Guid groupId, Guid personId, CancellationToken cancellationToken);

    /// <summary>The person's manager, active or not, or null when none is recorded.</summary>
    Task<PersonInfo?> GetManagerAsync(Guid personId, CancellationToken cancellationToken);

    /// <summary>Ids of the people, active or not, who sign in with this issuer and these subjects; those not known are left out.</summary>
    Task<IReadOnlyDictionary<string, Guid>> FindPeopleAsync(string issuer, IReadOnlyCollection<string> subjects, CancellationToken cancellationToken);

    /// <summary>
    /// People by identity provider subject, for showing who an audit entry's actor was. When several issuers share
    /// a subject, one of them is returned, so use the result for display only, never for access decisions.
    /// </summary>
    Task<IReadOnlyDictionary<string, PersonInfo>> GetPeopleBySubjectAsync(IReadOnlyCollection<string> subjects, CancellationToken cancellationToken);
}
