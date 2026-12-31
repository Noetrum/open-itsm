using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;

namespace Noetrum.Modules.Access.Tests;

internal static class Ids
{
    public static readonly Guid Admin = Guid.Parse("00000000-0000-0000-0000-0000000000ad");
    public static readonly Guid Alice = Guid.Parse("00000000-0000-0000-0000-00000000a11c");
    public static readonly Guid Bob = Guid.Parse("00000000-0000-0000-0000-000000000b0b");
    public static readonly Guid Bot = Guid.Parse("00000000-0000-0000-0000-000000000b07");
    public static readonly Guid Gone = Guid.Parse("00000000-0000-0000-0000-00000000dead");
    public static readonly Guid Network = Guid.Parse("00000000-0000-0000-0001-000000000001");
    public static readonly Guid Security = Guid.Parse("00000000-0000-0000-0001-000000000002");
}

/// <summary>The caller: a person with groups and roles. Set per request.</summary>
internal sealed class FakeIdentity : ICurrentCaller, ICurrentPerson
{
    public Guid? PersonId { get; set; }

    public PersonKind Kind { get; set; } = PersonKind.Person;

    public HashSet<Guid> Groups { get; set; } = [];

    public IReadOnlyList<RoleDefinition> Roles { get; set; } = [BuiltInRoles.SelfService];

    public void Set(Guid person, IEnumerable<Guid>? groups = null, params RoleDefinition[] roles)
    {
        PersonId = person;
        Groups = [.. groups ?? []];
        Roles = [BuiltInRoles.SelfService, .. roles];
    }

    ValueTask<Caller> ICurrentCaller.GetAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult(new Caller(PersonId?.ToString(), false, new HashSet<string>(), EffectivePermissions.FromRoles(Roles)));

    ValueTask<CurrentPerson?> ICurrentPerson.GetAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult(PersonId is { } id ? new CurrentPerson(id, Kind, Groups) : null);
}

internal sealed class FakeDirectory : IDirectory
{
    private static readonly Dictionary<Guid, PersonInfo> People = new()
    {
        [Ids.Admin] = new(Ids.Admin, "Admin", PersonKind.Person, true),
        [Ids.Alice] = new(Ids.Alice, "Alice", PersonKind.Person, true),
        [Ids.Bob] = new(Ids.Bob, "Bob", PersonKind.Person, true),
        [Ids.Bot] = new(Ids.Bot, "Monitoring", PersonKind.Service, true),
        [Ids.Gone] = new(Ids.Gone, "Gone", PersonKind.Person, false),
    };

    private static readonly Dictionary<Guid, GroupInfo> Groups = new()
    {
        [Ids.Network] = new(Ids.Network, "network", "Network"),
        [Ids.Security] = new(Ids.Security, "security", "Security"),
    };

    public Task<IReadOnlyDictionary<string, Guid>> FindPeopleAsync(string issuer, IReadOnlyCollection<string> subjects, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyDictionary<string, PersonInfo>> GetPeopleBySubjectAsync(IReadOnlyCollection<string> subjects, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, PersonInfo>>(new Dictionary<string, PersonInfo>(StringComparer.Ordinal));

    public Task<IReadOnlyDictionary<Guid, PersonInfo>> GetPeopleAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, PersonInfo>>(ids.Where(People.ContainsKey).Distinct().ToDictionary(id => id, id => People[id]));

    public Task<IReadOnlyDictionary<Guid, GroupInfo>> GetGroupsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, GroupInfo>>(ids.Where(Groups.ContainsKey).Distinct().ToDictionary(id => id, id => Groups[id]));

    public Task<IReadOnlyDictionary<string, IReadOnlyList<Guid>>> FindPeopleByNameAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyDictionary<string, IReadOnlyList<Guid>>> FindGroupsByNameAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<GroupInfo?> FindGroupByKeyAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(Groups.Values.FirstOrDefault(g => g.Key == key));

    public Task<PersonInfo?> GetManagerAsync(Guid personId, CancellationToken cancellationToken) => Task.FromResult<PersonInfo?>(null);

    public Task<bool> IsMemberAsync(Guid groupId, Guid personId, CancellationToken cancellationToken) => Task.FromResult(false);
}
