using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Data;
using Noetrum.Modules.People.Domain;
using Noetrum.SharedKernel.Domain;
using Npgsql;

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

        if (string.IsNullOrWhiteSpace(request.Issuer) || request.Issuer.Length > Person.IssuerMaxLength)
        {
            return PeopleError.Invalid("issuer", $"Issuer is required and at most {Person.IssuerMaxLength} characters.");
        }

        var subjectClaim = security.CurrentValue.SubjectClaimType;
        if (!string.Equals(request.SubjectClaim, subjectClaim, StringComparison.Ordinal))
        {
            LogWrongClaim(logger, source, request.SubjectClaim, subjectClaim);
            return PeopleError.Invalid("subjectClaim",
                $"Sign-ins are identified by the '{subjectClaim}' claim (Security:SubjectClaimType), so syncing by '{request.SubjectClaim}' would give everyone a second record.");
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
        catch (Exception ex) when (ex is DbUpdateException or NpgsqlException)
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

        foreach (var client in clients)
        {
            if (await client.FindAsync(owner, cancellationToken) is not null)
            {
                return PeopleError.Conflict("Another integration keeps this person current. Disable it first to take over.");
            }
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
    private static partial void LogWrongClaim(ILogger logger, string source, string sentClaim, string subjectClaim);

    [LoggerMessage(EventId = 5203, Level = LogLevel.Information, Message = "Person {PersonId} moves from directory source {OldSource}, no longer an enabled client, to {Source}")]
    private static partial void LogTakenOver(ILogger logger, Guid personId, string oldSource, string source);
}
