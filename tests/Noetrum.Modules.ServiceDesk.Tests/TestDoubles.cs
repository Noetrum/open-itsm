using System.Text.Json.Nodes;
using Noetrum.Authorization;
using Noetrum.Expressions.Queries;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Modules.Settings.Contracts;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Tests;

internal static class Ids
{
    public static readonly Guid Alice = Guid.Parse("00000000-0000-0000-0000-00000000a11c");
    public static readonly Guid Bob = Guid.Parse("00000000-0000-0000-0000-000000000b0b");
    public static readonly Guid Carol = Guid.Parse("00000000-0000-0000-0000-00000000ca01");
    public static readonly Guid Lee = Guid.Parse("00000000-0000-0000-0000-000000000133");
    public static readonly Guid Mia = Guid.Parse("00000000-0000-0000-0000-00000000013a");
    public static readonly Guid Bot = Guid.Parse("00000000-0000-0000-0000-000000000b07");
    public static readonly Guid Gone = Guid.Parse("00000000-0000-0000-0000-00000000dead");

    public static readonly Guid Network = Guid.Parse("00000000-0000-0000-0001-000000000001");
    public static readonly Guid Database = Guid.Parse("00000000-0000-0000-0001-000000000002");
    public static readonly Guid Hr = Guid.Parse("00000000-0000-0000-0001-000000000003");
}

internal static class Actors
{
    public static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Like the claims resolver: every person gets Self-Service plus their mapped role.</summary>
    public static Actor Person(Guid id, RoleDefinition? role = null, params Guid[] groups) =>
        new(id, groups.ToHashSet(), EffectivePermissions.FromRoles(role is null ? [BuiltInRoles.SelfService] : [BuiltInRoles.SelfService, role]));

    public static Actor WithoutPerson(RoleDefinition role) => Actor.Nobody with { Permissions = EffectivePermissions.FromRoles([role]) };

    public static WorkItem Item(Guid? requester = null, Guid? group = null, Guid? assignee = null, Guid? createdBy = null)
    {
        var item = WorkItem.Create(Guid.CreateVersion7(Now), "incident", "incident", "Printer on fire", null, 3,
            requester ?? Ids.Alice, createdBy ?? requester ?? Ids.Alice, Now, null, "new", StateCategory.New);
        item.Assign(group, assignee);
        return item;
    }
}

/// <summary>Stands in for the caller and their person record: tests set <see cref="Actor"/> per request.</summary>
internal sealed class FakeIdentity : ICurrentCaller, ICurrentPerson
{
    public Actor Actor { get; set; } = Actor.Nobody;

    ValueTask<Caller> ICurrentCaller.GetAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult(new Caller(Actor.PersonId?.ToString(), false, new HashSet<string>(), Actor.Permissions));

    ValueTask<CurrentPerson?> ICurrentPerson.GetAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult(Actor.PersonId is { } id ? new CurrentPerson(id, PersonKind.Person, Actor.GroupIds) : null);
}

/// <summary>
/// Alice, Bob, Carol, Lee, Mia (active people), Bot (a service), Gone (inactive). Bob is in Network,
/// Carol in Database, Lee in both.
/// </summary>
internal sealed class FakeDirectory : IDirectory
{
    private static readonly Dictionary<Guid, PersonInfo> People = new()
    {
        [Ids.Alice] = new(Ids.Alice, "Alice", PersonKind.Person, true),
        [Ids.Bob] = new(Ids.Bob, "Bob", PersonKind.Person, true),
        [Ids.Carol] = new(Ids.Carol, "Carol", PersonKind.Person, true),
        [Ids.Lee] = new(Ids.Lee, "Lee", PersonKind.Person, true),
        [Ids.Mia] = new(Ids.Mia, "Mia", PersonKind.Person, true),
        [Ids.Bot] = new(Ids.Bot, "Monitoring", PersonKind.Service, true),
        [Ids.Gone] = new(Ids.Gone, "Gone", PersonKind.Person, false),
    };

    private static readonly Dictionary<Guid, GroupInfo> Groups = new()
    {
        [Ids.Network] = new(Ids.Network, "network", "Network"),
        [Ids.Database] = new(Ids.Database, "database", "Database"),
        [Ids.Hr] = new(Ids.Hr, "hr", "HR"),
    };

    private static readonly HashSet<(Guid Group, Guid Person)> Members =
        [(Ids.Network, Ids.Bob), (Ids.Database, Ids.Carol), (Ids.Network, Ids.Lee), (Ids.Database, Ids.Lee), (Ids.Hr, Ids.Gone), (Ids.Network, Ids.Bot)];

    /// <summary>Subjects are person ids, as <see cref="FakeIdentity"/> reports them.</summary>
    public Task<IReadOnlyDictionary<string, Guid>> FindPeopleAsync(string issuer, IReadOnlyCollection<string> subjects, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyDictionary<string, PersonInfo>> GetPeopleBySubjectAsync(IReadOnlyCollection<string> subjects, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, PersonInfo>>(subjects.Distinct(StringComparer.Ordinal)
            .Where(s => Guid.TryParse(s, out var id) && People.ContainsKey(id))
            .ToDictionary(s => s, s => People[Guid.Parse(s)], StringComparer.Ordinal));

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

    public Task<bool> IsMemberAsync(Guid groupId, Guid personId, CancellationToken cancellationToken) =>
        Task.FromResult(Members.Contains((groupId, personId)));
}

/// <summary>Nobody may do anything while they're away.</summary>
internal sealed class FakePersonPermissions : IPersonPermissions
{
    public Task<IReadOnlyDictionary<Guid, PersonAccess>> GetAsync(IReadOnlyCollection<Guid> personIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, PersonAccess>>(new Dictionary<Guid, PersonAccess>());
}

/// <summary>No one can be reached: these tests never start approvals.</summary>
internal sealed class FakeContactDirectory : IContactDirectory
{
    public Task<IReadOnlyDictionary<Guid, ContactInfo>> GetContactsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, ContactInfo>>(new Dictionary<Guid, ContactInfo>());

    public Task<IReadOnlyList<Guid>> GetActiveMemberIdsAsync(Guid groupId, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>([]);

    public Task<IReadOnlyList<EmailMatch>> FindActivePeopleByEmailAsync(string email, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EmailMatch>>([]);
}

/// <summary>
/// Core work item types plus <c>security_incident : incident</c>, which requires <c>ext.severity</c>
/// (mirrors what the Metadata module would return).
/// </summary>
internal sealed class FakeTypeSchemaService : ITypeSchemaService
{
    private static readonly Dictionary<string, TypeSchemaInfo> Types = new(StringComparer.Ordinal)
    {
        ["work_item"] = new("work_item", "Work Item", BaseFamily.WorkItem, true, ["work_item"], "work_item"),
        ["incident"] = new("incident", "Incident", BaseFamily.WorkItem, false, ["work_item", "incident"], "incident"),
        ["security_incident"] = new("security_incident", "Security Incident", BaseFamily.WorkItem, false, ["work_item", "incident", "security_incident"], "incident"),
        ["server"] = new("server", "Server", BaseFamily.ConfigurationItem, false, ["configuration_item", "computer", "server"], "server"),
    };

    /// <summary>Mirrors the Metadata module's built-in work item lifecycle.</summary>
    public static LifecycleInfo DefaultLifecycle { get; } = new(
        "new",
        [
            new("new", "New", StateCategory.New, true),
            new("in_progress", "In progress", StateCategory.Active, true),
            new("on_hold", "On hold", StateCategory.Pending, true),
            new("resolved", "Resolved", StateCategory.Resolved, true),
            new("closed", "Closed", StateCategory.Closed, true),
        ],
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["new"] = ["in_progress", "on_hold", "resolved", "closed"],
            ["in_progress"] = ["on_hold", "resolved"],
            ["on_hold"] = ["in_progress", "resolved"],
            ["resolved"] = ["in_progress", "closed"],
            ["closed"] = [],
        });

    /// <summary>Per-type lifecycle overrides; work item types without one use <see cref="DefaultLifecycle"/>.</summary>
    public Dictionary<string, LifecycleInfo?> Lifecycles { get; } = new(StringComparer.Ordinal);

    public List<(string TypeKey, JsonObject Record, JsonObject? Previous)> Validations { get; } = [];

    public Task<TypeSchemaInfo?> GetTypeAsync(string typeKey, CancellationToken cancellationToken) =>
        Task.FromResult(Types.GetValueOrDefault(typeKey));

    /// <summary>Simulates rules: receives a copy of the record and the previous state, mutates the copy, returns what it set.</summary>
    public Func<JsonObject, JsonObject?, IReadOnlyList<RuleApplication>>? Rules { get; set; }

    public Task<PreparedRecord> PrepareAsync(string typeKey, JsonObject record, JsonObject? previous, CancellationToken cancellationToken)
    {
        Validations.Add((typeKey, record, previous));
        var prepared = record.DeepClone().AsObject();
        var applied = Rules?.Invoke(prepared, previous) ?? [];
        IReadOnlyList<FieldError> errors = typeKey == "security_incident" && prepared["ext"]?["severity"] is null
            ? [new FieldError("ext.severity", "required", "Severity is required.")]
            : [];
        return Task.FromResult(new PreparedRecord(prepared, errors, applied));
    }

    public Task<LifecycleInfo?> GetLifecycleAsync(string typeKey, CancellationToken cancellationToken) =>
        Task.FromResult(Lifecycles.TryGetValue(typeKey, out var lifecycle)
            ? lifecycle
            : Types.GetValueOrDefault(typeKey)?.Family == BaseFamily.WorkItem ? DefaultLifecycle : null);
}

internal sealed class FakeSystemSettings : ISystemSettings
{
    public Dictionary<string, int> Values { get; } = new(StringComparer.Ordinal);

    public Task<int> GetAsync(string key, CancellationToken cancellationToken) => Task.FromResult(Values[key]);
}

internal sealed class FakeValueListReader : IValueListReader
{
    public Task<IReadOnlyList<ListValueInfo>?> GetValuesAsync(string listKey, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ListValueInfo>?>(null);
}

/// <summary>No fields beyond those every work item has.</summary>
internal sealed class FakeSearchFieldCatalog : ISearchFieldCatalog
{
    public Task<IReadOnlyList<SearchField>> ListAsync(BaseFamily family, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SearchField>>([]);
}
