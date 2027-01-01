using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Data;
using Noetrum.Modules.People.Domain;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.People.Application;

/// <summary>
/// Just-in-time provisioning: finds or creates the person for a sign-in, keeps their profile current
/// and reconciles memberships of IdP-linked groups with the token's group claims.
/// </summary>
public sealed partial class PersonProvisioner(
    PeopleDbContext db,
    TimeProvider timeProvider,
    IOptionsMonitor<PeopleOptions> options,
    IOptionsMonitor<SecurityOptions> security,
    IEnumerable<IServiceClientSource> clients,
    ILogger<PersonProvisioner> logger)
{
    public async Task<CurrentPerson?> EnsureAsync(SignInProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var now = timeProvider.GetUtcNow();

        Person person;
        try
        {
            person = await FindOrCreateAsync(profile, now, cancellationToken);
            if (!person.IsActive)
            {
                LogInactive(logger, person.Id);
                return null;
            }

            RefreshProfile(person, profile, now);
            if (person.ClaimsSyncedAt is not { } syncedAt || IsDue(syncedAt, now))
            {
                await SyncClaimMembershipsAsync(person, profile, now, cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // A concurrent request for the same person won the race; use what it wrote.
            LogRace(logger);
            db.ChangeTracker.Clear();
            person = await db.Persons.SingleAsync(p => p.Issuer == profile.Issuer && p.Subject == profile.Subject, cancellationToken);
            if (!person.IsActive)
            {
                LogInactive(logger, person.Id);
                return null;
            }
        }

        var groupIds = await db.Memberships.AsNoTracking()
            .Where(m => m.PersonId == person.Id)
            .Select(m => m.GroupId)
            .ToListAsync(cancellationToken);

        return new CurrentPerson(person.Id, person.Kind, groupIds.ToHashSet());
    }

    private async Task<Person> FindOrCreateAsync(SignInProfile profile, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var person = await db.Persons.SingleOrDefaultAsync(p => p.Issuer == profile.Issuer && p.Subject == profile.Subject, cancellationToken);
        if (person is not null)
        {
            return person;
        }

        person = Person.Create(OrderedIds.Next(now), profile.Issuer, profile.Subject, profile.Kind, profile.DisplayName, profile.Email, now, profile.EmailVerified);
        db.Persons.Add(person);
        LogProvisioned(logger, person.Id, person.Kind);
        return person;
    }

    /// <summary>
    /// Whether the interval since <paramref name="last"/> has passed. A time in the future means the clock was set back, which is due too:
    /// waiting for it to catch up would keep roles and memberships someone has lost.
    /// </summary>
    private bool IsDue(DateTimeOffset last, DateTimeOffset now) => now < last || now - last >= options.CurrentValue.ClaimSyncInterval;

    private void RefreshProfile(Person person, SignInProfile profile, DateTimeOffset now)
    {
        // A synced person's details come from the directory; the token's could differ, and the two would keep undoing each other.
        if (person.DirectorySource is null &&
            (person.DisplayName != profile.DisplayName || person.Email != profile.Email || person.EmailVerified != profile.EmailVerified))
        {
            person.UpdateProfile(profile.DisplayName, profile.Email, profile.EmailVerified);
        }

        if (IsDue(person.LastSeenAt, now))
        {
            person.MarkSeen(now);
        }
    }

    private async Task SyncClaimMembershipsAsync(Person person, SignInProfile profile, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!profile.GroupsComplete)
        {
            LogGroupOverage(logger, person.Id);
            return;
        }

        person.SetRoleGroups(profile.Kind == PersonKind.Person ? profile.Groups.Where(security.CurrentValue.GroupRoleMappings.ContainsKey) : []);

        var synced = await GetDirectoryGroupsAsync(cancellationToken);
        var claimed = profile.Groups.ToList();
        var linked = await db.Groups.AsNoTracking()
            .Where(g => g.ExternalId != null && claimed.Contains(g.ExternalId) && !synced.Contains(g.Id))
            .Select(g => g.Id)
            .ToListAsync(cancellationToken);

        var existing = db.Entry(person).State == EntityState.Added
            ? []
            : await db.Memberships.Where(m => m.PersonId == person.Id).ToListAsync(cancellationToken);

        var added = 0;
        foreach (var groupId in linked.Where(id => existing.All(m => m.GroupId != id)))
        {
            db.Memberships.Add(new GroupMembership(OrderedIds.Next(now), groupId, person.Id, MembershipSource.IdentityProvider, now));
            added++;
        }

        var removed = existing.Where(m => m.Source == MembershipSource.IdentityProvider && !linked.Contains(m.GroupId) && !synced.Contains(m.GroupId)).ToList();
        db.Memberships.RemoveRange(removed);

        person.MarkClaimsSynced(now);
        if (added > 0 || removed.Count > 0)
        {
            LogSynced(logger, person.Id, added, removed.Count);
        }
    }

    /// <summary>
    /// Groups whose members an enabled integration syncs. A token without the groups claim would otherwise empty them at
    /// every sign-in. When the integration is disabled, sign-ins take over again, so no membership outlives both.
    /// </summary>
    private async Task<List<Guid>> GetDirectoryGroupsAsync(CancellationToken cancellationToken)
    {
        var groups = await db.Groups.AsNoTracking()
            .Where(g => g.DirectorySource != null)
            .Select(g => new { g.Id, Source = g.DirectorySource! })
            .ToListAsync(cancellationToken);
        var synced = new List<Guid>();
        foreach (var source in groups.GroupBy(g => g.Source, g => g.Id, StringComparer.Ordinal))
        {
            if (await clients.IsEnabledAsync(source.Key, cancellationToken))
            {
                synced.AddRange(source);
            }
        }

        return synced;
    }

    internal static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.IsUniqueViolation();

    [LoggerMessage(EventId = 5000, Level = LogLevel.Information, Message = "Provisioned {Kind} {PersonId} on first sign-in")]
    private static partial void LogProvisioned(ILogger logger, Guid personId, PersonKind kind);

    [LoggerMessage(EventId = 5001, Level = LogLevel.Information, Message = "Synced group claims for {PersonId}: {Added} added, {Removed} removed")]
    private static partial void LogSynced(ILogger logger, Guid personId, int added, int removed);

    [LoggerMessage(EventId = 5002, Level = LogLevel.Warning, Message = "Token for {PersonId} has an incomplete groups claim (overage); group sync skipped")]
    private static partial void LogGroupOverage(ILogger logger, Guid personId);

    [LoggerMessage(EventId = 5003, Level = LogLevel.Warning, Message = "Inactive person {PersonId} signed in; treated as unknown")]
    private static partial void LogInactive(ILogger logger, Guid personId);

    [LoggerMessage(EventId = 5004, Level = LogLevel.Debug, Message = "Concurrent provisioning detected; reloaded person")]
    private static partial void LogRace(ILogger logger);
}
