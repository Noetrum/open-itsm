using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Data;
using Noetrum.Persistence;

namespace Noetrum.Modules.People.Application;

internal sealed class DirectoryService(PeopleDbContext db, IOptionsMonitor<PeopleOptions> options) : IDirectory, IContactDirectory, ISignInDirectory
{
    public async Task<IReadOnlyDictionary<Guid, PersonInfo>> GetPeopleAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, PersonInfo>();
        }

        var wanted = ids.Distinct().ToList();
        return await db.Persons.AsNoTracking()
            .Where(p => wanted.Contains(p.Id))
            .Select(p => new PersonInfo(p.Id, p.DisplayName, p.Kind, p.IsActive))
            .ToDictionaryAsync(p => p.Id, cancellationToken);
    }

    public Task<IReadOnlyDictionary<string, IReadOnlyList<Guid>>> FindPeopleByNameAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken) =>
        ByNameAsync(names, name => db.Persons.AsNoTracking().WhereContainsIgnoringCase(db.Database, name, p => p.DisplayName).OrderBy(p => p.Id).Select(p => p.Id), cancellationToken);

    public Task<IReadOnlyDictionary<string, IReadOnlyList<Guid>>> FindGroupsByNameAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken) =>
        ByNameAsync(names, name => db.Groups.AsNoTracking().WhereContainsIgnoringCase(db.Database, name, g => g.Name, g => g.Key).OrderBy(g => g.Id).Select(g => g.Id), cancellationToken);

    private static async Task<IReadOnlyDictionary<string, IReadOnlyList<Guid>>> ByNameAsync(
        IReadOnlyCollection<string> names, Func<string, IQueryable<Guid>> find, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(names);
        var found = new Dictionary<string, IReadOnlyList<Guid>>(StringComparer.Ordinal);
        foreach (var name in names.Distinct(StringComparer.Ordinal))
        {
            found[name] = await find(name).Take(IDirectory.MaxNameMatches + 1).ToListAsync(cancellationToken);
        }

        return found;
    }

    public async Task<GroupInfo?> FindGroupByKeyAsync(string key, CancellationToken cancellationToken) =>
        await db.Groups.AsNoTracking().Where(g => g.Key == key).Select(g => new GroupInfo(g.Id, g.Key, g.Name)).SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, GroupInfo>> GetGroupsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, GroupInfo>();
        }

        var wanted = ids.Distinct().ToList();
        return await db.Groups.AsNoTracking()
            .Where(g => wanted.Contains(g.Id))
            .Select(g => new GroupInfo(g.Id, g.Key, g.Name))
            .ToDictionaryAsync(g => g.Id, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, PersonInfo>> GetPeopleBySubjectAsync(IReadOnlyCollection<string> subjects, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        if (subjects.Count == 0)
        {
            return new Dictionary<string, PersonInfo>(StringComparer.Ordinal);
        }

        var wanted = subjects.Distinct(StringComparer.Ordinal).ToList();
        var found = await db.Persons.AsNoTracking()
            .Where(p => wanted.Contains(p.Subject))
            .OrderBy(p => p.Id)
            .Select(p => new { p.Subject, Info = new PersonInfo(p.Id, p.DisplayName, p.Kind, p.IsActive) })
            .ToListAsync(cancellationToken);

        var bySubject = new Dictionary<string, PersonInfo>(StringComparer.Ordinal);
        foreach (var person in found)
        {
            bySubject.TryAdd(person.Subject, person.Info);
        }

        return bySubject;
    }

    public async Task<IReadOnlyDictionary<string, Guid>> FindPeopleAsync(string issuer, IReadOnlyCollection<string> subjects, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        var wanted = subjects.Distinct(StringComparer.Ordinal).ToList();
        return await db.Persons.AsNoTracking()
            .Where(p => p.Issuer == issuer && p.Kind == PersonKind.Person && wanted.Contains(p.Subject))
            .ToDictionaryAsync(p => p.Subject, p => p.Id, StringComparer.Ordinal, cancellationToken);
    }

    public async Task<IReadOnlyList<PersonSignIn>> GetActivePeopleAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var wanted = ids.Distinct().ToList();
        var people = await db.Persons.AsNoTracking()
            .Where(p => wanted.Contains(p.Id) && p.IsActive && p.Kind == PersonKind.Person)
            .Select(p => new { p.Id, p.Subject, p.RoleGroups })
            .ToListAsync(cancellationToken);
        var memberships = (await db.Memberships.AsNoTracking()
            .Where(m => wanted.Contains(m.PersonId))
            .Select(m => new { m.PersonId, m.GroupId })
            .ToListAsync(cancellationToken)).ToLookup(m => m.PersonId, m => m.GroupId);
        return [.. people.Select(p => new PersonSignIn(p.Id, p.Subject, memberships[p.Id].ToHashSet(), p.RoleGroups))];
    }

    public Task<PersonInfo?> GetManagerAsync(Guid personId, CancellationToken cancellationToken) =>
        db.Persons.AsNoTracking()
            .Where(p => p.Id == personId)
            .Join(db.Persons, p => p.ManagerId, m => m.Id, (_, m) => new PersonInfo(m.Id, m.DisplayName, m.Kind, m.IsActive))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<bool> IsMemberAsync(Guid groupId, Guid personId, CancellationToken cancellationToken) =>
        db.Memberships.AsNoTracking().AnyAsync(m => m.GroupId == groupId && m.PersonId == personId, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, ContactInfo>> GetContactsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, ContactInfo>();
        }

        var wanted = ids.Distinct().ToList();
        return await db.Persons.AsNoTracking()
            .Where(p => wanted.Contains(p.Id))
            .Select(p => new ContactInfo(p.Id, p.DisplayName, p.Email, p.Kind, p.IsActive))
            .ToDictionaryAsync(p => p.Id, cancellationToken);
    }

    public async Task<IReadOnlyList<EmailMatch>> FindActivePeopleByEmailAsync(string email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);
        var wanted = email.Trim();
        if (wanted.Length == 0 || wanted.Length > Domain.Person.EmailMaxLength)
        {
            return [];
        }

        // Two is enough to know the address is ambiguous. Unverified addresses still count towards that, so a
        // second person claiming the address blocks the match rather than letting the verified one through silently.
        var trustUnverified = options.CurrentValue.TrustUnverifiedEmail;
        var matches = await db.Persons.AsNoTracking()
            .Where(p => p.IsActive && p.Kind == PersonKind.Person && p.Email != null)
            .WhereLikeIgnoringCase(db.Database, p => p.Email, TextMatching.EscapeLike(wanted))
            .OrderBy(p => p.Id)
            .Select(p => new EmailMatch(p.Id, p.Subject, p.DisplayName, p.EmailVerified || trustUnverified))
            .Take(2)
            .ToListAsync(cancellationToken);
        return matches;
    }

    public async Task<IReadOnlyList<Guid>> GetActiveMemberIdsAsync(Guid groupId, int limit, CancellationToken cancellationToken) =>
        await db.Memberships.AsNoTracking()
            .Where(m => m.GroupId == groupId)
            .Join(db.Persons.Where(p => p.IsActive), m => m.PersonId, p => p.Id, (m, p) => p.Id)
            .OrderBy(id => id)
            .Take(limit)
            .ToListAsync(cancellationToken);
}
