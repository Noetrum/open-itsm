using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Authorization;
using Noetrum.Modules.People.Application;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Data;
using Noetrum.Modules.People.Domain;

namespace Noetrum.Modules.People.Tests;

public sealed class PeopleServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);
    private readonly FakeCaller _caller = new();
    private readonly FakePrivilegedGroups _privileged = new();
    private readonly DbContextOptions<PeopleDbContext> _options = new DbContextOptionsBuilder<PeopleDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    private readonly Guid _admin;
    private readonly Guid _alice;

    public PeopleServiceTests()
    {
        using var db = new PeopleDbContext(_options);
        _admin = AddPerson(db, "admin", "Sec Admin");
        _alice = AddPerson(db, "alice", "Alice");
        db.SaveChanges();
        ActAs(_admin, BuiltInRoles.SecurityAdmin);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Guid AddPerson(PeopleDbContext db, string subject, string name)
    {
        var person = Person.Create(Guid.NewGuid(), "", subject, PersonKind.Person, name, $"{subject}@example.test", Start);
        db.Persons.Add(person);
        return person.Id;
    }

    private void ActAs(Guid person, params RoleDefinition[] roles)
    {
        _caller.Caller = new Caller(person.ToString(), false, new HashSet<string>(), EffectivePermissions.FromRoles([BuiltInRoles.SelfService, .. roles]));
        _caller.Person = new CurrentPerson(person, PersonKind.Person, new HashSet<Guid>());
    }

    private async Task<T> Run<T>(Func<PeopleService, Task<T>> action)
    {
        await using var db = new PeopleDbContext(_options);
        return await action(new PeopleService(db, _caller, _caller, _privileged, _time, NullLogger<PeopleService>.Instance));
    }

    private async Task<Guid> CreateGroup(string key, string? externalId = null) =>
        (await Run(s => s.CreateGroupAsync(new CreateGroupRequest(key, key.ToUpperInvariant(), null, externalId), Ct))).Value!.Id;

    [Theory]
    [InlineData(null, "Name", "key")]
    [InlineData("Network", "Name", "key")]
    [InlineData("a", "Name", "key")]
    [InlineData("1net", "Name", "key")]
    [InlineData("network", " ", "name")]
    public async Task Group_input_is_validated(string? key, string name, string field)
    {
        var result = await Run(s => s.CreateGroupAsync(new CreateGroupRequest(key, name, null, null), Ct));

        Assert.Equal(PeopleErrorKind.Validation, result.Error?.Kind);
        Assert.True(result.Error!.Errors.ContainsKey(field));
    }

    [Fact]
    public async Task Duplicate_key_or_external_id_conflicts()
    {
        await CreateGroup("network", "idp-net");

        var sameKey = await Run(s => s.CreateGroupAsync(new CreateGroupRequest("network", "Other", null, null), Ct));
        var sameExternal = await Run(s => s.CreateGroupAsync(new CreateGroupRequest("network2", "Other", null, "idp-net"), Ct));

        Assert.Equal(PeopleErrorKind.Conflict, sameKey.Error?.Kind);
        Assert.Equal(PeopleErrorKind.Conflict, sameExternal.Error?.Kind);
    }

    [Fact]
    public async Task Members_are_added_idempotently_and_removed()
    {
        var group = await CreateGroup("network");

        Assert.True((await Run(s => s.AddMemberAsync(group, _alice, Ct))).Value);
        Assert.False((await Run(s => s.AddMemberAsync(group, _alice, Ct))).Value);
        var detail = await Run(s => s.GetGroupAsync(group, Ct));
        Assert.Equal([new GroupMemberDto(_alice, "Alice", MembershipSource.Manual)], detail.Value!.Members);

        Assert.True((await Run(s => s.RemoveMemberAsync(group, _alice, Ct))).Value);
        Assert.Equal(PeopleErrorKind.NotFound, (await Run(s => s.RemoveMemberAsync(group, _alice, Ct))).Error?.Kind);
    }

    [Fact]
    public async Task Unknown_group_or_person_is_not_found()
    {
        var group = await CreateGroup("network");

        Assert.Equal(PeopleErrorKind.NotFound, (await Run(s => s.AddMemberAsync(Guid.NewGuid(), _alice, Ct))).Error?.Kind);
        Assert.Equal(PeopleErrorKind.NotFound, (await Run(s => s.AddMemberAsync(group, Guid.NewGuid(), Ct))).Error?.Kind);
    }

    [Fact]
    public async Task Nobody_changes_their_own_memberships()
    {
        var group = await CreateGroup("network");

        var add = await Run(s => s.AddMemberAsync(group, _admin, Ct));
        var remove = await Run(s => s.RemoveMemberAsync(group, _admin, Ct));

        Assert.Equal(PeopleErrorKind.Forbidden, add.Error?.Kind);
        Assert.Equal(PeopleErrorKind.Forbidden, remove.Error?.Kind);
    }

    [Fact]
    public async Task Members_of_a_group_with_a_privileged_role_need_the_privileged_permission()
    {
        var admins = await CreateGroup("admins");
        var team = await CreateGroup("network");
        _privileged.Ids.Add(admins);

        ActAs(_admin, new RoleDefinition("group_manager", "Group manager", "", IsPrivileged: true, IsBuiltIn: false, [new(CorePermissions.GroupsManage)]));
        Assert.Equal(PeopleErrorKind.Forbidden, (await Run(s => s.AddMemberAsync(admins, _alice, Ct))).Error?.Kind);
        Assert.Equal(PeopleErrorKind.Forbidden, (await Run(s => s.RemoveMemberAsync(admins, _alice, Ct))).Error?.Kind);
        Assert.True((await Run(s => s.AddMemberAsync(team, _alice, Ct))).Value);

        ActAs(_admin, BuiltInRoles.SecurityAdmin);
        Assert.True((await Run(s => s.AddMemberAsync(admins, _alice, Ct))).Value);
        Assert.True((await Run(s => s.RemoveMemberAsync(admins, _alice, Ct))).Value);
    }

    [Fact]
    public async Task Synced_memberships_cannot_be_removed_but_can_be_made_manual()
    {
        var group = await CreateGroup("network", "idp-net");
        await using (var db = new PeopleDbContext(_options))
        {
            db.Memberships.Add(new GroupMembership(Guid.NewGuid(), group, _alice, MembershipSource.IdentityProvider, Start));
            await db.SaveChangesAsync(Ct);
        }

        Assert.Equal(PeopleErrorKind.Conflict, (await Run(s => s.RemoveMemberAsync(group, _alice, Ct))).Error?.Kind);
        Assert.True((await Run(s => s.AddMemberAsync(group, _alice, Ct))).Value);
        Assert.True((await Run(s => s.RemoveMemberAsync(group, _alice, Ct))).Value);
    }

    [Fact]
    public async Task Email_and_external_ids_are_hidden_without_management_permissions()
    {
        await CreateGroup("network", "idp-net");
        ActAs(_admin, BuiltInRoles.Agent);

        var alice = await Run(s => s.GetPersonAsync(_alice, Ct));
        var self = await Run(s => s.GetPersonAsync(_admin, Ct));
        var groups = await Run(s => s.ListGroupsAsync(Ct));

        Assert.Null(alice.Value!.Email);
        Assert.Equal("admin@example.test", self.Value!.Email);
        Assert.Null(Assert.Single(groups).ExternalId);
    }

    [Fact]
    public async Task Me_includes_email_and_groups()
    {
        var group = await CreateGroup("network");
        ActAs(_admin, BuiltInRoles.SecurityAdmin);
        await Run(s => s.AddMemberAsync(group, _alice, Ct));
        ActAs(_alice);

        var me = await Run(s => s.GetMeAsync(Ct));

        Assert.Equal("alice@example.test", me.Value!.Email);
        Assert.Equal(["network"], me.Value.Groups.Select(g => g.Key));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public async Task Search_limit_is_bounded(int limit) =>
        Assert.Equal(PeopleErrorKind.Validation, (await Run(s => s.SearchAsync(null, limit, Ct))).Error?.Kind);
}
