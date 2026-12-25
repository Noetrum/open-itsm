using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Data;

namespace Noetrum.Modules.People.Application;

internal sealed class DirectoryService(PeopleDbContext db) : IDirectory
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

    public Task<bool> IsMemberAsync(Guid groupId, Guid personId, CancellationToken cancellationToken) =>
        db.Memberships.AsNoTracking().AnyAsync(m => m.GroupId == groupId && m.PersonId == personId, cancellationToken);
}
