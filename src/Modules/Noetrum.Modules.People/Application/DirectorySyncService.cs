using System.Data.Common;
using System.Net.Mail;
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
/// Keeps people current from a directory (such as Microsoft Entra ID) on behalf of an integration. A person belongs to
/// the first integration that syncs them; another can take over only once that one is disabled or removed.
/// </summary>
public sealed partial class DirectorySyncService(
    PeopleDbContext db,
    ICurrentCaller currentCaller,
    IEnumerable<IServiceClientSource> clients,
    IOptionsMonitor<SecurityOptions> security,
    TimeProvider timeProvider,
    ILogger<DirectorySyncService> logger)
{
    public const int MaxBatch = 100;
    public const int DefaultPageSize = 200;
    public const int MaxPageSize = 1000;
    public const int MaxMembers = 20_000;

    public async Task<PeopleResult<DirectoryPeoplePage>> ListAsync(Guid? after, int? limit, CancellationToken cancellationToken)
    {
        if (await SourceAsync(cancellationToken) is not { } source)
        {
            return IntegrationsOnly();
        }

        var take = limit ?? DefaultPageSize;
        if (take is < 1 or > MaxPageSize)
        {
            return PeopleError.Invalid("limit", $"Limit must be between 1 and {MaxPageSize}.");
        }

        var people = await db.Persons.AsNoTracking()
            .Where(p => p.DirectorySource == source && (after == null || p.Id > after))
            .OrderBy(p => p.Id)
            .Take(take + 1)
            .Select(p => new DirectoryPersonDto(p.Id, p.Issuer, p.Subject, p.IsActive))
            .ToListAsync(cancellationToken);
        return people.Count > take
            ? new DirectoryPeoplePage(people[..take], people[take - 1].Id)
            : new DirectoryPeoplePage(people, null);
    }

    public async Task<PeopleResult<DirectorySyncResponse>> SyncAsync(DirectorySyncRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await SourceAsync(cancellationToken) is not { } source)
        {
            return IntegrationsOnly();
        }

        if (IdentityProblem(source, request.Issuer, request.SubjectClaim) is { } problem)
        {
            return problem;
        }

        if (request.People is not { Count: > 0 and <= MaxBatch } entries)
        {
            return PeopleError.Invalid("people", $"Send between 1 and {MaxBatch} people.");
        }

        var repeated = entries.Where(e => e?.Subject is not null).GroupBy(e => e.Subject, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (repeated.Count > 0)
        {
            return PeopleError.Invalid("people", $"Each subject may appear once per batch; repeated: {string.Join(", ", repeated.Take(5))}.");
        }

        var results = new List<DirectorySyncResult>(entries.Count);
        foreach (var entry in entries)
        {
            // Each entry starts clean, so a failed one leaves nothing tracked for the next to save.
            db.ChangeTracker.Clear();
            results.Add(await ApplyAsync(source, request.Issuer, entry, cancellationToken));
        }

        var created = results.Count(r => r.Outcome == DirectorySyncOutcome.Created);
        var updated = results.Count(r => r.Outcome == DirectorySyncOutcome.Updated);
        var failed = results.Count(r => r.Outcome == DirectorySyncOutcome.Failed);
        LogSynced(logger, source, created, updated, results.Count - created - updated - failed, failed);
        return new DirectorySyncResponse(results);
    }

    /// <summary>
    /// Makes a linked group's synced members exactly the people named. Members an administrator added stay, as they do
    /// for sign-ins. From then on, sign-ins leave this group alone while the integration is enabled.
    /// </summary>
    public async Task<PeopleResult<DirectoryMembersResponse>> SyncMembersAsync(Guid groupId, DirectoryMembersRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await SourceAsync(cancellationToken) is not { } source)
        {
            return IntegrationsOnly();
        }

        if (IdentityProblem(source, request.Issuer, request.SubjectClaim) is { } problem)
        {
            return problem;
        }

        if (request.Subjects is not { Count: <= MaxMembers })
        {
            return PeopleError.Invalid("subjects", $"Send the group's whole membership, at most {MaxMembers} people.");
        }

        var group = await db.Groups.SingleOrDefaultAsync(g => g.Id == groupId, cancellationToken);
        if (group is null)
        {
            return PeopleError.NotFound("Group not found.");
        }

        if (group.ExternalId is null)
        {
            return PeopleError.Conflict("This group isn't linked to an identity provider group, so its members are managed in Noetrum.");
        }

        if (group.DirectorySource is { } owner && owner != source && await clients.IsEnabledAsync(owner, cancellationToken))
        {
            return PeopleError.Conflict("Another integration syncs this group. Disable it first to take over.");
        }

        var subjects = request.Subjects.Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.Ordinal).ToList();
        var wanted = (await db.Persons.AsNoTracking()
            .Where(p => p.Issuer == request.Issuer && p.Kind == PersonKind.Person && subjects.Contains(p.Subject))
            .Select(p => p.Id)
            .ToListAsync(cancellationToken)).ToHashSet();
        var existing = await db.Memberships.Where(m => m.GroupId == groupId).ToListAsync(cancellationToken);

        var now = timeProvider.GetUtcNow();
        var added = wanted.Except(existing.Select(m => m.PersonId)).ToList();
        var removed = existing.Where(m => m.Source == MembershipSource.IdentityProvider && !wanted.Contains(m.PersonId)).ToList();
        db.Memberships.AddRange(added.Select(personId => new GroupMembership(OrderedIds.Next(now), groupId, personId, MembershipSource.IdentityProvider, now)));
        db.Memberships.RemoveRange(removed);
        group.ManageFromDirectory(source);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || PersonProvisioner.IsUniqueViolation(ex))
        {
            return PeopleError.Conflict("The group's members changed during the sync; send them again.");
        }

        LogMembersSynced(logger, groupId, source, added.Count, removed.Count, subjects.Count - wanted.Count);
        return new DirectoryMembersResponse(added.Count, removed.Count, subjects.Count - wanted.Count);
    }

    /// <summary>Why the people named can't be matched to sign-ins, or null.</summary>
    private PeopleError? IdentityProblem(string source, string? issuer, string? sentClaim)
    {
        if (string.IsNullOrWhiteSpace(issuer) || issuer.Length > Person.IssuerMaxLength)
        {
            return PeopleError.Invalid("issuer", $"Issuer is required and at most {Person.IssuerMaxLength} characters.");
        }

        var subjectClaim = security.CurrentValue.SubjectClaimType;
        if (string.Equals(sentClaim, subjectClaim, StringComparison.Ordinal))
        {
            return null;
        }

        LogWrongClaim(logger, source, sentClaim, subjectClaim);
        return PeopleError.Invalid("subjectClaim",
            $"Sign-ins are identified by the '{subjectClaim}' claim (Security:SubjectClaimType), so people synced by '{sentClaim}' wouldn't match theirs.");
    }

    private async Task<DirectorySyncResult> ApplyAsync(string source, string issuer, DirectoryPersonEntry? entry, CancellationToken cancellationToken)
    {
        if (entry is null || Problem(entry) is not null)
        {
            return Failed(entry?.Subject, (entry is null ? null : Problem(entry)) ?? PeopleError.Invalid("subject", "Each entry needs a subject."));
        }

        try
        {
            var person = await db.Persons.SingleOrDefaultAsync(p => p.Issuer == issuer && p.Subject == entry.Subject, cancellationToken);
            if (person is null && !entry.IsActive)
            {
                return new DirectorySyncResult(entry.Subject, DirectorySyncOutcome.Unchanged, null);
            }

            if (person is not null && await OwnershipProblemAsync(person, source, cancellationToken) is { } owned)
            {
                return Failed(entry.Subject, owned);
            }

            var created = person is null;
            if (person is null)
            {
                var now = timeProvider.GetUtcNow();
                person = Person.Create(OrderedIds.Next(now), issuer, entry.Subject, PersonKind.Person, entry.DisplayName!.Trim(), Email(entry), now, entry.EmailVerified);
                db.Persons.Add(person);
            }

            person.ManageFromDirectory(source);
            person.SetActive(entry.IsActive);
            if (entry.IsActive)
            {
                person.UpdateProfile(entry.DisplayName!.Trim(), Email(entry), entry.EmailVerified);
                if (await ApplyManagerAsync(person, issuer, entry.ManagerSubject, cancellationToken) is { } problem)
                {
                    return Failed(entry.Subject, PeopleError.Invalid("managerSubject", problem));
                }
            }

            var changed = await db.SaveChangesAsync(cancellationToken) > 0;
            return new DirectorySyncResult(entry.Subject, created ? DirectorySyncOutcome.Created : changed ? DirectorySyncOutcome.Updated : DirectorySyncOutcome.Unchanged, person.Id);
        }
        catch (Exception ex) when (ex is DbUpdateException or DbException)
        {
            // Such as the person signing in for the first time just now. Earlier entries are saved, so only this one is reported.
            LogEntryFailed(logger, entry.Subject, ex);
            return Failed(entry.Subject, PeopleError.Conflict("This person couldn't be saved; try again."));
        }
    }

    /// <summary>Sets or clears a manager the directory gave; one an administrator chose is left alone.</summary>
    private async Task<string?> ApplyManagerAsync(Person person, string issuer, string? managerSubject, CancellationToken cancellationToken)
    {
        if (person.ManagerId is not null && !person.ManagerFromDirectory)
        {
            return null;
        }

        if (string.IsNullOrEmpty(managerSubject))
        {
            person.SetManager(null);
            return null;
        }

        var managerId = await db.Persons.Where(p => p.Issuer == issuer && p.Subject == managerSubject).Select(p => (Guid?)p.Id).SingleOrDefaultAsync(cancellationToken);
        if (managerId is null)
        {
            return "Their manager isn't known yet. Send managers before the people who report to them.";
        }

        if (await ReportingLines.ProblemAsync(db, person.Id, managerId.Value, cancellationToken) is { } problem)
        {
            return problem;
        }

        person.SetManager(managerId, fromDirectory: true);
        return null;
    }

    private async Task<PeopleError?> OwnershipProblemAsync(Person person, string source, CancellationToken cancellationToken)
    {
        if (person.Kind != PersonKind.Person)
        {
            return PeopleError.Conflict("That subject is an integration, not a person.");
        }

        if (person.DirectorySource is not { } owner || owner == source)
        {
            return null;
        }

        if (await clients.IsEnabledAsync(owner, cancellationToken))
        {
            return PeopleError.Conflict("Another integration keeps this person current. Disable it first to take over.");
        }

        LogTakenOver(logger, person.Id, owner, source);
        return null;
    }

    private static PeopleError? Problem(DirectoryPersonEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Subject) || entry.Subject.Length > Person.SubjectMaxLength)
        {
            return PeopleError.Invalid("subject", $"Subject is required and at most {Person.SubjectMaxLength} characters.");
        }

        if (!entry.IsActive)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(entry.DisplayName) || entry.DisplayName.Trim().Length > Person.DisplayNameMaxLength)
        {
            return PeopleError.Invalid("displayName", $"Display name is required and at most {Person.DisplayNameMaxLength} characters.");
        }

        return Email(entry) is { } email && (email.Length > Person.EmailMaxLength || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
            ? PeopleError.Invalid("email", $"Email must be a valid address of at most {Person.EmailMaxLength} characters.")
            : null;
    }

    private static string? Email(DirectoryPersonEntry entry) => string.IsNullOrWhiteSpace(entry.Email) ? null : entry.Email.Trim();

    private static DirectorySyncResult Failed(string? subject, PeopleError error) =>
        new(subject ?? string.Empty, DirectorySyncOutcome.Failed, null, error.Errors);

    private static PeopleError IntegrationsOnly() =>
        PeopleError.Forbidden("Directory sync is for integrations: call with an integration client's token or API key.");

    private async Task<string?> SourceAsync(CancellationToken cancellationToken)
    {
        var caller = await currentCaller.GetAsync(cancellationToken);
        return caller is { IsServicePrincipal: true, ClientId: { Length: > 0 and <= Person.DirectorySourceMaxLength } clientId } ? clientId : null;
    }

    [LoggerMessage(EventId = 5200, Level = LogLevel.Information, Message = "Directory sync by {Source}: {Created} created, {Updated} updated, {Unchanged} unchanged, {Failed} failed")]
    private static partial void LogSynced(ILogger logger, string source, int created, int updated, int unchanged, int failed);

    [LoggerMessage(EventId = 5201, Level = LogLevel.Warning, Message = "Directory sync of {Subject} couldn't be saved")]
    private static partial void LogEntryFailed(ILogger logger, string subject, Exception exception);

    [LoggerMessage(EventId = 5202, Level = LogLevel.Warning, Message = "Refused a directory sync by {Source}: it uses the {SentClaim} claim but sign-ins use {SubjectClaim}")]
    private static partial void LogWrongClaim(ILogger logger, string source, string? sentClaim, string subjectClaim);

    [LoggerMessage(EventId = 5204, Level = LogLevel.Information, Message = "Members of group {GroupId} synced by {Source}: {Added} added, {Removed} removed, {Unknown} unknown")]
    private static partial void LogMembersSynced(ILogger logger, Guid groupId, string source, int added, int removed, int unknown);

    [LoggerMessage(EventId = 5203, Level = LogLevel.Information, Message = "Person {PersonId} moves from directory source {OldSource}, no longer an enabled client, to {Source}")]
    private static partial void LogTakenOver(ILogger logger, Guid personId, string oldSource, string source);
}
