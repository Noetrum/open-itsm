using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.Access.Data;
using Noetrum.Modules.People.Contracts;

namespace Noetrum.Modules.Access.Application;

/// <summary>The same roles as at sign-in: configured ones, and those assigned to the person or their groups.</summary>
internal sealed class PersonPermissions(
    AccessDbContext db,
    ISignInDirectory people,
    RoleCatalog roles,
    IOptionsMonitor<SecurityOptions> security,
    TimeProvider timeProvider) : IPersonPermissions
{
    public async Task<IReadOnlyDictionary<Guid, PersonAccess>> GetAsync(IReadOnlyCollection<Guid> personIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(personIds);
        var found = await people.GetActivePeopleAsync(personIds, cancellationToken);
        if (found.Count == 0)
        {
            return new Dictionary<Guid, PersonAccess>();
        }

        var now = timeProvider.GetUtcNow();
        var ids = found.Select(p => p.Id).ToList();
        var groups = found.SelectMany(p => p.GroupIds).Distinct().ToList();
        var assignments = await db.Assignments.AsNoTracking()
            .Where(a => (a.PersonId != null && ids.Contains(a.PersonId.Value)) || (a.GroupId != null && groups.Contains(a.GroupId.Value)))
            .Where(a => a.ExpiresAt == null || a.ExpiresAt > now)
            .Select(a => new { a.PersonId, a.GroupId, a.RoleKey })
            .ToListAsync(cancellationToken);

        var keys = assignments.Select(a => a.RoleKey).Distinct(StringComparer.Ordinal).ToList();
        var definitions = keys.Count == 0
            ? []
            : (await roles.GetManyAsync(keys, cancellationToken)).ToDictionary(r => r.Key, StringComparer.Ordinal);

        var settings = security.CurrentValue;
        return found.ToDictionary(p => p.Id, p =>
        {
            var assigned = assignments
                .Where(a => a.PersonId == p.Id || (a.GroupId is { } g && p.GroupIds.Contains(g)))
                .Select(a => definitions.GetValueOrDefault(a.RoleKey))
                .OfType<RoleDefinition>();
            var held = ConfiguredRoles.For(settings, p.Subject, p.RoleGroups).Concat(assigned).DistinctBy(r => r.Key, StringComparer.Ordinal);
            return new PersonAccess(p.GroupIds, EffectivePermissions.FromRoles(held));
        });
    }
}
