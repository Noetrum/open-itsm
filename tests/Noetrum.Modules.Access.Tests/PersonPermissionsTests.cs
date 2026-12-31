using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Authorization;
using Noetrum.Modules.Access.Application;
using Noetrum.Modules.Access.Data;
using Noetrum.Modules.Access.Domain;
using Noetrum.Modules.People.Contracts;

namespace Noetrum.Modules.Access.Tests;

/// <summary>Permissions of people who aren't signed in.</summary>
public sealed class PersonPermissionsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Team = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<IReadOnlyList<string>> RolesAsync(PersonSignIn person, params RoleAssignment[] assignments)
    {
        var database = Guid.NewGuid().ToString();
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(new FakeTimeProvider(Now))
            .AddSingleton(new PermissionCatalog([new CorePermissions()]))
            .AddSingleton<ISignInDirectory>(new FakeSignIns(person))
            .AddDbContext<AccessDbContext>(o => o.UseInMemoryDatabase(database))
            .Configure<SecurityOptions>(o =>
            {
                o.BootstrapAdmins = ["root"];
                o.GroupRoleMappings["idp-desk"] = ["service_desk_manager"];
                o.GroupRoleMappings["idp-security"] = ["security_admin"];
            })
            .AddScoped<RoleCatalog>()
            .AddScoped<PersonPermissions>()
            .BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccessDbContext>();
        db.Assignments.AddRange(assignments);
        await db.SaveChangesAsync(Ct);

        var found = await scope.ServiceProvider.GetRequiredService<PersonPermissions>().GetAsync([person.Id, Guid.NewGuid()], Ct);
        return [.. Assert.Single(found).Value.Permissions.RoleKeys.Order(StringComparer.Ordinal)];
    }

    private static PersonSignIn Person(string subject = "ada", params string[] roleGroups) => new(Guid.NewGuid(), subject, new HashSet<Guid> { Team }, roleGroups);

    private static RoleAssignment Assignment(string role, Guid? person = null, Guid? group = null, DateTimeOffset? expires = null) =>
        new(Guid.NewGuid(), role, person, group, expires, null, Guid.NewGuid(), Now.AddDays(-7));

    [Fact]
    public async Task Roles_come_from_configuration_and_unexpired_assignments_to_the_person_and_their_groups()
    {
        var ada = Person("ada", "idp-desk");
        Assert.Equal(["agent", "auditor", "self_service", "service_desk_manager"], await RolesAsync(
            ada,
            Assignment("auditor", person: ada.Id),
            Assignment("agent", group: Team),
            Assignment("cmdb_manager", person: ada.Id, expires: Now),
            Assignment("team_lead", person: Guid.NewGuid()),
            Assignment("knowledge_manager", group: Guid.NewGuid())));
    }

    [Fact]
    public async Task Configuration_counts_as_it_does_at_sign_in()
    {
        Assert.Equal(["self_service"], await RolesAsync(Person("ada", "idp-security", "idp-no-longer-mapped")));
        Assert.Equal(["self_service", "system_administrator"], await RolesAsync(Person("root")));
    }

    private sealed class FakeSignIns(PersonSignIn person) : ISignInDirectory
    {
        public Task<IReadOnlyList<PersonSignIn>> GetActivePeopleAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PersonSignIn>>(ids.Contains(person.Id) ? [person] : []);
    }
}
