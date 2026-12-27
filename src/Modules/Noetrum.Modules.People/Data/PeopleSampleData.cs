using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Domain;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.People.Data;

/// <summary>
/// Sample people and teams. The first nine are the sample Keycloak realm's users (same subjects), so signing in as
/// them finds their tickets; the rest are requesters and team members who never sign in. Existing people and groups with the same
/// subject or key are reused, so people who signed in before keep their records.
/// </summary>
internal sealed class PeopleSampleData(PeopleDbContext db, TimeProvider timeProvider) : ISampleDataLoader
{
    internal sealed record SamplePerson(string Key, string Subject, string Name, string Email);

    internal sealed record SampleGroup(string Key, string Name, string Description, string[] Members);

    internal static readonly SamplePerson[] People =
    [
        new("admin", "2f0c7c52-8b0e-4f4e-9a53-000000000001", "Ada Admin", "admin@noetrum.test"),
        new("agent", "2f0c7c52-8b0e-4f4e-9a53-000000000002", "Alex Agent", "agent@noetrum.test"),
        new("lead", "2f0c7c52-8b0e-4f4e-9a53-000000000003", "Lee Lead", "lead@noetrum.test"),
        new("manager", "2f0c7c52-8b0e-4f4e-9a53-000000000004", "Morgan Manager", "manager@noetrum.test"),
        new("config", "2f0c7c52-8b0e-4f4e-9a53-000000000005", "Casey Config", "config@noetrum.test"),
        new("user", "2f0c7c52-8b0e-4f4e-9a53-000000000006", "Uma User", "user@noetrum.test"),
        new("knowledge", "2f0c7c52-8b0e-4f4e-9a53-000000000007", "Kim Knowledge", "knowledge@noetrum.test"),
        new("cmdb", "2f0c7c52-8b0e-4f4e-9a53-000000000008", "Cody Cmdb", "cmdb@noetrum.test"),
        new("cab", "2f0c7c52-8b0e-4f4e-9a53-000000000009", "Casey Cab", "cab@noetrum.test"),
        new("priya", "sample-priya", "Priya Shah", "priya.shah@noetrum.test"),
        new("tom", "sample-tom", "Tom Becker", "tom.becker@noetrum.test"),
        new("sofia", "sample-sofia", "Sofia Rossi", "sofia.rossi@noetrum.test"),
        new("daniel", "sample-daniel", "Daniel Okafor", "daniel.okafor@noetrum.test"),
        new("mei", "sample-mei", "Mei Tanaka", "mei.tanaka@noetrum.test"),
        new("lucas", "sample-lucas", "Lucas Martin", "lucas.martin@noetrum.test"),
        new("nina", "sample-nina", "Nina Kowalski", "nina.kowalski@noetrum.test"),
        new("omar", "sample-omar", "Omar Haddad", "omar.haddad@noetrum.test"),
        new("hannah", "sample-hannah", "Hannah Weber", "hannah.weber@noetrum.test"),
        new("james", "sample-james", "James Murphy", "james.murphy@noetrum.test"),
        new("aisha", "sample-aisha", "Aisha Rahman", "aisha.rahman@noetrum.test"),
        new("pedro", "sample-pedro", "Pedro Alves", "pedro.alves@noetrum.test"),
        new("ingrid", "sample-ingrid", "Ingrid Larsen", "ingrid.larsen@noetrum.test"),
        new("ben", "sample-ben", "Ben Carter", "ben.carter@noetrum.test"),
    ];

    internal static readonly SampleGroup[] Groups =
    [
        new("service-desk", "Service Desk", "First line: takes every new ticket.", ["agent", "lead", "nina", "omar"]),
        new("network", "Network", "Network, VPN and firewalls.", ["lead", "omar"]),
        new("network-approvers", "Network approvers", "Approve changes for the Network team.", ["lead"]),
        new("server-team", "Server Team", "Servers, databases and hosting.", ["agent", "nina"]),
        new("applications", "Applications", "Business applications such as payroll and the website.", ["agent", "nina"]),
        new("cab", "Change advisory board", "Approves normal changes.", ["cab", "manager"]),
        new("ecab", "Emergency change advisory board", "Approves emergency changes.", ["cab", "manager"]),
    ];

    /// <summary>Who reports to whom, so requests that need a manager's approval have one.</summary>
    internal static readonly (string Person, string Manager)[] Managers =
    [
        ("agent", "lead"),
        ("lead", "manager"),
        ("user", "manager"),
        ("priya", "manager"),
        ("tom", "manager"),
        ("sofia", "priya"),
        ("daniel", "priya"),
        ("mei", "priya"),
        ("lucas", "priya"),
        ("nina", "lead"),
        ("omar", "lead"),
        ("hannah", "manager"),
        ("james", "hannah"),
        ("aisha", "hannah"),
        ("pedro", "hannah"),
        ("ingrid", "tom"),
        ("ben", "tom"),
    ];

    public int Order => 10;

    // People appear as soon as anyone signs in, so they never block loading.
    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        var now = timeProvider.GetUtcNow();

        var subjects = People.Select(p => p.Subject).ToArray();
        var existing = await db.Persons.Where(p => p.Issuer == data.Issuer && subjects.Contains(p.Subject)).ToDictionaryAsync(p => p.Subject, cancellationToken);
        foreach (var sample in People)
        {
            if (!existing.TryGetValue(sample.Subject, out var person))
            {
                person = Person.Create(OrderedIds.Next(now), data.Issuer, sample.Subject, PersonKind.Person, sample.Name, sample.Email, now, emailVerified: true);
                db.Persons.Add(person);
            }

            data.Add(SampleDataSet.Kinds.Person, sample.Key, person.Id);
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var (key, managerKey) in Managers)
        {
            var id = data.Get(SampleDataSet.Kinds.Person, key);
            var person = await db.Persons.SingleAsync(p => p.Id == id, cancellationToken);
            if (person.ManagerId is null)
            {
                person.SetManager(data.Get(SampleDataSet.Kinds.Person, managerKey));
            }
        }

        var keys = Groups.Select(g => g.Key).ToArray();
        var groups = await db.Groups.Where(g => keys.Contains(g.Key)).ToDictionaryAsync(g => g.Key, StringComparer.Ordinal, cancellationToken);
        var memberships = await db.Memberships.Select(m => new { m.GroupId, m.PersonId }).ToListAsync(cancellationToken);
        foreach (var sample in Groups)
        {
            if (!groups.TryGetValue(sample.Key, out var group))
            {
                group = new Group(OrderedIds.Next(now), sample.Key, sample.Name, sample.Description, externalId: null, now);
                db.Groups.Add(group);
            }

            data.Add(SampleDataSet.Kinds.Group, sample.Key, group.Id);
            foreach (var member in sample.Members.Select(m => data.Get(SampleDataSet.Kinds.Person, m)))
            {
                if (!memberships.Any(m => m.GroupId == group.Id && m.PersonId == member))
                {
                    db.Memberships.Add(new GroupMembership(OrderedIds.Next(now), group.Id, member, MembershipSource.Manual, now));
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
