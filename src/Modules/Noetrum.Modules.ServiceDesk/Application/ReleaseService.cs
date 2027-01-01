using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="Changes">How many changes it has, also those you can't see.</param>
public sealed record ReleaseSummary(Guid Id, string Name, ReleaseStatus Status, DateTimeOffset? PlannedStartAt, DateTimeOffset? PlannedEndAt, int Changes);

/// <param name="IsTruncated">Whether there are more than the 200 listed.</param>
public sealed record ReleaseList(IReadOnlyList<ReleaseSummary> Items, bool IsTruncated);

public sealed record ReleaseChangeDto(
    Guid Id, string Number, string Title, string StatusLabel, StateCategory StateCategory, DateTimeOffset? PlannedStartAt, DateTimeOffset? PlannedEndAt);

/// <param name="Changes">Those you can read, by planned start.</param>
/// <param name="HiddenChanges">How many more it has that you can't read.</param>
/// <param name="Version">For If-Match.</param>
public sealed record ReleaseDto(
    Guid Id, string Name, ReleaseStatus Status, string? Description, string? Plan, DateTimeOffset? PlannedStartAt, DateTimeOffset? PlannedEndAt,
    IReadOnlyList<ReleaseChangeDto> Changes, int HiddenChanges, DateTimeOffset UpdatedAt, string Version);

/// <param name="Plan">Steps, tests and how to go back.</param>
public sealed record SaveReleaseRequest(
    string Name, ReleaseStatus Status = ReleaseStatus.Planning, string? Description = null, string? Plan = null, DateTimeOffset? PlannedStartAt = null, DateTimeOffset? PlannedEndAt = null);

/// <param name="Release">Null when the change isn't in one.</param>
public sealed record WorkItemReleaseDto(ReleaseSummary? Release);

/// <summary>
/// Releases, which group changes. Reading requires <c>releases.read</c>, changes <c>releases.manage</c>. The release gives no
/// access to its changes: readers see those within their own reach, and how many others there are.
/// </summary>
public sealed partial class ReleaseService(ServiceDeskDbContext db, WorkItemService workItems, TimeProvider timeProvider, ILogger<ReleaseService> logger)
{
    private const int ListLimit = 200;
    private const string Change = "change";
    private static readonly WorkItemError Missing = WorkItemError.Missing("Release not found.");
    private static readonly WorkItemError Changed = WorkItemError.PreconditionFailedBecause("The release changed since you read it. Reload it and try again.");

    /// <summary>Those still to come first, the earliest window first; then the finished ones, the newest first.</summary>
    public async Task<ReleaseList> ListAsync(CancellationToken cancellationToken)
    {
        var page = await Summaries(db.Releases.AsNoTracking()
                .OrderBy(r => r.Status == ReleaseStatus.Completed || r.Status == ReleaseStatus.Cancelled ? 1 : 0)
                .ThenBy(r => r.Status == ReleaseStatus.Completed || r.Status == ReleaseStatus.Cancelled || r.PlannedStartAt == null ? 1 : 0)
                .ThenBy(r => r.Status == ReleaseStatus.Completed || r.Status == ReleaseStatus.Cancelled ? null : r.PlannedStartAt)
                .ThenByDescending(r => r.Id)
                .Take(ListLimit + 1))
            .ToListAsync(cancellationToken);
        return new ReleaseList([.. page.Take(ListLimit)], page.Count > ListLimit);
    }

    public async Task<WorkItemResult<ReleaseDto>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Releases.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken) is { } release
            ? await ToDtoAsync(release, cancellationToken)
            : Missing;

    /// <summary>The release a change is in, for people who can read the change.</summary>
    public async Task<WorkItemResult<WorkItemReleaseDto>> OfWorkItemAsync(Guid workItemId, CancellationToken cancellationToken) =>
        await workItems.CanReadAsync(workItemId, cancellationToken)
            ? new WorkItemReleaseDto(await Summaries(db.Releases.AsNoTracking().Where(r => db.ReleaseChanges.Any(c => c.ReleaseId == r.Id && c.WorkItemId == workItemId)))
                .SingleOrDefaultAsync(cancellationToken))
            : WorkItemError.NotFound;

    public async Task<WorkItemResult<ReleaseDto>> CreateAsync(SaveReleaseRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = timeProvider.GetUtcNow();
        var release = new Release(OrderedIds.Next(now), now);
        db.Releases.Add(release);
        return await WriteAsync(release, request, cancellationToken);
    }

    public async Task<WorkItemResult<ReleaseDto>> UpdateAsync(Guid id, SaveReleaseRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await FindForWriteAsync(id, ifMatch, cancellationToken);
        return found.Value is { } release ? await WriteAsync(release, request, cancellationToken) : found.Error!;
    }

    public async Task<WorkItemError?> DeleteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var found = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (found.Value is not { } release)
        {
            return found.Error;
        }

        // Through the change tracker, so the audit log records what was in it.
        db.ReleaseChanges.RemoveRange(await db.ReleaseChanges.Where(c => c.ReleaseId == id).ToListAsync(cancellationToken));
        db.Releases.Remove(release);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed;
        }

        LogDeleted(logger, id);
        return null;
    }

    /// <summary>Puts a change the caller can read in the release. Succeeds when it's there already.</summary>
    public async Task<WorkItemError?> AddChangeAsync(Guid id, Guid workItemId, CancellationToken cancellationToken)
    {
        if (!await db.Releases.AnyAsync(r => r.Id == id, cancellationToken))
        {
            return Missing;
        }

        if (await workItems.GetReadableDtosAsync([workItemId], cancellationToken) is not [var item])
        {
            return WorkItemError.NotFound;
        }

        if (item.CoreTypeKey != Change)
        {
            return WorkItemError.Invalid("changeId", "Only changes go in a release.");
        }

        if (await db.ReleaseChanges.AsNoTracking().SingleOrDefaultAsync(c => c.WorkItemId == workItemId, cancellationToken) is { } existing)
        {
            return existing.ReleaseId == id ? null : InAnother;
        }

        if (await db.ReleaseChanges.CountAsync(c => c.ReleaseId == id, cancellationToken) >= Release.MaxChanges)
        {
            return WorkItemError.Conflict($"A release can have at most {Release.MaxChanges} changes.");
        }

        db.ReleaseChanges.Add(new ReleaseChange(OrderedIds.Next(timeProvider.GetUtcNow()), id, workItemId));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return await db.ReleaseChanges.AnyAsync(c => c.ReleaseId == id && c.WorkItemId == workItemId, cancellationToken) ? null : InAnother;
        }

        LogAdded(logger, workItemId, id);
        return null;
    }

    /// <summary>Takes a change the caller can read out of the release.</summary>
    public async Task<WorkItemError?> RemoveChangeAsync(Guid id, Guid workItemId, CancellationToken cancellationToken)
    {
        if (!await workItems.CanReadAsync(workItemId, cancellationToken)
            || await db.ReleaseChanges.SingleOrDefaultAsync(c => c.ReleaseId == id && c.WorkItemId == workItemId, cancellationToken) is not { } link)
        {
            return WorkItemError.Missing("This change isn't in the release.");
        }

        db.ReleaseChanges.Remove(link);
        await db.SaveChangesAsync(cancellationToken);
        LogRemoved(logger, workItemId, id);
        return null;
    }

    private static WorkItemError InAnother => WorkItemError.Conflict("This change is in another release. Take it out of that one first.");

    private IQueryable<ReleaseSummary> Summaries(IQueryable<Release> releases) =>
        releases.Select(r => new ReleaseSummary(r.Id, r.Name, r.Status, r.PlannedStartAt, r.PlannedEndAt, db.ReleaseChanges.Count(c => c.ReleaseId == r.Id)));

    private async Task<WorkItemResult<Release>> FindForWriteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return WorkItemError.PreconditionRequired;
        }

        if (await db.Releases.SingleOrDefaultAsync(r => r.Id == id, cancellationToken) is not { } release)
        {
            return Missing;
        }

        return EntityTag.TryParse(ifMatch, out var expected) && expected == release.Version ? release : Changed;
    }

    private async Task<WorkItemResult<ReleaseDto>> WriteAsync(Release release, SaveReleaseRequest request, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > Release.NameMaxLength || request.Name.Any(char.IsControl))
        {
            errors["name"] = [$"A name is required, of at most {Release.NameMaxLength} characters."];
        }

        if (!Enum.IsDefined(request.Status))
        {
            errors["status"] = [$"Status must be one of {string.Join(", ", Enum.GetNames<ReleaseStatus>())}."];
        }

        if (request.Description?.Trim().Length > Release.DescriptionMaxLength)
        {
            errors["description"] = [$"Use at most {Release.DescriptionMaxLength} characters."];
        }

        if (request.Plan?.Trim().Length > Release.PlanMaxLength)
        {
            errors["plan"] = [$"Use at most {Release.PlanMaxLength} characters."];
        }

        if (request.PlannedEndAt <= request.PlannedStartAt)
        {
            errors["plannedEndAt"] = ["It must end after it starts."];
        }

        if (errors.Count > 0)
        {
            return WorkItemError.Invalid(errors);
        }

        release.Replace(
            request.Name.Trim(), request.Status, Trimmed(request.Description), Trimmed(request.Plan), request.PlannedStartAt?.ToUniversalTime(), request.PlannedEndAt?.ToUniversalTime(),
            timeProvider.GetUtcNow());
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed;
        }

        LogSaved(logger, release.Id, release.Status);
        return await ToDtoAsync(release, cancellationToken);
    }

    private async Task<ReleaseDto> ToDtoAsync(Release release, CancellationToken cancellationToken)
    {
        var ids = await db.ReleaseChanges.AsNoTracking().Where(c => c.ReleaseId == release.Id).Select(c => c.WorkItemId).ToListAsync(cancellationToken);
        var changes = (await workItems.GetReadableDtosAsync(ids, cancellationToken))
            .OrderBy(c => c.Itil.PlannedStartAt is null).ThenBy(c => c.Itil.PlannedStartAt).ThenBy(c => c.Id)
            .Select(c => new ReleaseChangeDto(c.Id, c.Number, c.Title, c.StatusLabel, c.StateCategory, c.Itil.PlannedStartAt, c.Itil.PlannedEndAt))
            .ToList();
        return new ReleaseDto(
            release.Id, release.Name, release.Status, release.Description, release.Plan, release.PlannedStartAt, release.PlannedEndAt, changes, ids.Count - changes.Count, release.UpdatedAt,
            EntityTag.Format(release.Version));
    }

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    [LoggerMessage(EventId = 4420, Level = LogLevel.Information, Message = "Release {ReleaseId} saved as {Status}")]
    private static partial void LogSaved(ILogger logger, Guid releaseId, ReleaseStatus status);

    [LoggerMessage(EventId = 4421, Level = LogLevel.Information, Message = "Release {ReleaseId} deleted")]
    private static partial void LogDeleted(ILogger logger, Guid releaseId);

    [LoggerMessage(EventId = 4422, Level = LogLevel.Information, Message = "Change {WorkItemId} added to release {ReleaseId}")]
    private static partial void LogAdded(ILogger logger, Guid workItemId, Guid releaseId);

    [LoggerMessage(EventId = 4423, Level = LogLevel.Information, Message = "Change {WorkItemId} taken out of release {ReleaseId}")]
    private static partial void LogRemoved(ILogger logger, Guid workItemId, Guid releaseId);
}
