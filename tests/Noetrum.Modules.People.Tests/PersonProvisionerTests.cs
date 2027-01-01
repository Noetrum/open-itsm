using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Authorization;
using Noetrum.Modules.People.Application;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Data;
using Noetrum.Modules.People.Domain;

namespace Noetrum.Modules.People.Tests;

public sealed class PersonProvisionerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);
    private readonly DbContextOptions<PeopleDbContext> _options = new DbContextOptionsBuilder<PeopleDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    private readonly Guid _network;
    private readonly Guid _database;
    private readonly Guid _appOnly;

    public PersonProvisionerTests()
    {
        using var db = new PeopleDbContext(_options);
        _network = AddGroup(db, "network", "idp-network");
        _database = AddGroup(db, "database", "idp-database");
        _appOnly = AddGroup(db, "app_only", null);
        db.SaveChanges();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Guid AddGroup(PeopleDbContext db, string key, string? externalId)
    {
        var group = new Group(Guid.NewGuid(), key, key, null, externalId, Start);
        db.Groups.Add(group);
        return group.Id;
    }

    private static SignInProfile Profile(string subject = "u1", string name = "Alice", bool complete = true, params string[] groups) =>
        new("https://idp", subject, PersonKind.Person, name, $"{subject}@example.test", groups.ToHashSet(StringComparer.Ordinal), complete);

    private async Task<CurrentPerson?> SignIn(SignInProfile profile, TimeSpan? interval = null, params string[] enabledClients)
    {
        await using var db = new PeopleDbContext(_options);
        var options = new StaticOptionsMonitor<PeopleOptions>(new PeopleOptions { ClaimSyncInterval = interval ?? TimeSpan.FromMinutes(5) });
        var security = new StaticOptionsMonitor<SecurityOptions>(new SecurityOptions { GroupRoleMappings = { ["idp-agents"] = ["agent"], ["idp-desk"] = ["service_desk_manager"] } });
        return await new PersonProvisioner(db, _time, options, security, [new FakeClients(enabledClients)], NullLogger<PersonProvisioner>.Instance).EnsureAsync(profile, Ct);
    }

    private sealed class FakeClients(string[] enabled) : IServiceClientSource
    {
        public ValueTask<ServiceClient?> FindAsync(string clientId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(enabled.Contains(clientId) ? new ServiceClient(clientId, clientId, [], null) : null);
    }

    [Fact]
    public async Task Sign_ins_remember_only_the_groups_that_give_roles()
    {
        async Task<List<string>> RoleGroups()
        {
            await using var db = new PeopleDbContext(_options);
            return (await db.Persons.SingleAsync(Ct)).RoleGroups;
        }

        await SignIn(Profile(groups: ["idp-network", "idp-desk", "idp-agents"]), TimeSpan.Zero);
        Assert.Equal(["idp-agents", "idp-desk"], await RoleGroups());

        // An incomplete groups claim says nothing about what they lost.
        await SignIn(Profile(complete: false), TimeSpan.Zero);
        Assert.Equal(["idp-agents", "idp-desk"], await RoleGroups());

        await SignIn(Profile(groups: ["idp-agents"]), TimeSpan.Zero);
        Assert.Equal(["idp-agents"], await RoleGroups());
        await SignIn(Profile(), TimeSpan.Zero);
        Assert.Empty(await RoleGroups());
    }

    [Fact]
    public async Task Sign_ins_leave_a_directory_synced_group_alone_until_its_integration_is_disabled()
    {
        var person = (await SignIn(Profile(groups: "idp-network"), TimeSpan.Zero))!.Id;
        await using (var db = new PeopleDbContext(_options))
        {
            (await db.Groups.SingleAsync(g => g.Id == _network, Ct)).ManageFromDirectory("entra");
            (await db.Groups.SingleAsync(g => g.Id == _database, Ct)).ManageFromDirectory("entra");
            await db.SaveChangesAsync(Ct);
        }

        // Neither removed for the missing claim, nor added for the present one.
        await SignIn(Profile(groups: "idp-database"), TimeSpan.Zero, "entra");
        Assert.Equal((_network, person), Assert.Single((await Memberships()).Select(m => (m.GroupId, m.PersonId))));

        await SignIn(Profile(groups: "idp-database"), TimeSpan.Zero);
        Assert.Equal(_database, Assert.Single(await Memberships()).GroupId);
    }

    private async Task<List<GroupMembership>> Memberships()
    {
        await using var db = new PeopleDbContext(_options);
        return await db.Memberships.AsNoTracking().ToListAsync(Ct);
    }

    [Fact]
    public async Task First_sign_in_creates_the_person_and_later_ones_reuse_it()
    {
        var first = await SignIn(Profile());
        var second = await SignIn(Profile());

        Assert.NotNull(first);
        Assert.Equal(first.Id, second!.Id);
        await using var db = new PeopleDbContext(_options);
        var person = await db.Persons.SingleAsync(Ct);
        Assert.Equal(("https://idp", "u1", "Alice"), (person.Issuer, person.Subject, person.DisplayName));
    }

    [Fact]
    public async Task Same_subject_from_another_issuer_is_a_different_person()
    {
        var a = await SignIn(Profile());
        var b = await SignIn(Profile() with { Issuer = "https://other-idp" });

        Assert.NotEqual(a!.Id, b!.Id);
    }

    [Fact]
    public async Task Profile_changes_are_picked_up()
    {
        await SignIn(Profile(name: "Alice"));
        await SignIn(Profile(name: "Alice Smith"));

        await using var db = new PeopleDbContext(_options);
        Assert.Equal("Alice Smith", (await db.Persons.SingleAsync(Ct)).DisplayName);
    }

    [Fact]
    public async Task Linked_group_claims_become_memberships()
    {
        var person = await SignIn(Profile(groups: ["idp-network", "unrelated", "app_only"]));

        Assert.Equal([_network], person!.GroupIds);
        Assert.All(await Memberships(), m => Assert.Equal(MembershipSource.IdentityProvider, m.Source));
    }

    [Fact]
    public async Task Dropped_claims_remove_synced_but_not_manual_memberships()
    {
        var person = await SignIn(Profile(groups: ["idp-network", "idp-database"]), TimeSpan.Zero);
        await using (var db = new PeopleDbContext(_options))
        {
            db.Memberships.Add(new GroupMembership(Guid.NewGuid(), _appOnly, person!.Id, MembershipSource.Manual, Start));
            (await db.Memberships.SingleAsync(m => m.GroupId == _database, Ct)).MakeManual();
            await db.SaveChangesAsync(Ct);
        }

        var after = await SignIn(Profile(groups: []), TimeSpan.Zero);

        Assert.Equal(new[] { _database, _appOnly }.Order(), after!.GroupIds.Order());
    }

    [Fact]
    public async Task Sync_waits_for_the_interval()
    {
        await SignIn(Profile(groups: ["idp-network"]));

        var tooSoon = await SignIn(Profile(groups: []));
        _time.Advance(TimeSpan.FromMinutes(5));
        var due = await SignIn(Profile(groups: []));

        Assert.Equal([_network], tooSoon!.GroupIds);
        Assert.Empty(due!.GroupIds);
    }

    [Fact]
    public async Task A_clock_set_back_does_not_keep_lost_groups()
    {
        await SignIn(Profile(groups: "idp-network"));
        _time.AdjustTime(_time.GetUtcNow().AddHours(-1));

        var person = await SignIn(Profile());

        Assert.Empty(person!.GroupIds);
        Assert.Empty(await Memberships());
    }

    [Fact]
    public async Task Group_overage_leaves_memberships_alone()
    {
        await SignIn(Profile(groups: ["idp-network"]), TimeSpan.Zero);

        var after = await SignIn(Profile(complete: false), TimeSpan.Zero);

        Assert.Equal([_network], after!.GroupIds);
    }
}
