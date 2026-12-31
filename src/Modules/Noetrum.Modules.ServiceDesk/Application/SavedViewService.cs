using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <param name="Filter">JSON Logic for the <c>filter</c> parameter of the work item list.</param>
/// <param name="Search">Text for the list's <c>q</c> parameter, if any.</param>
/// <param name="Sort">The list's <c>sort</c> parameter; null for its default order.</param>
/// <param name="GroupBy">A field for the <c>by</c> parameter of the list's groups; null when the list isn't grouped.</param>
/// <param name="Columns">Field paths in order, at most 30; null when the view shows the person's usual columns.</param>
public sealed record SavedViewDto(Guid Id, string Name, string Filter, string? Search, DateTimeOffset UpdatedAt, string? Sort = null, string? GroupBy = null, IReadOnlyList<string>? Columns = null);

/// <inheritdoc cref="SavedViewDto"/>
public sealed record SaveViewRequest(string Name, string Filter, string? Search = null, string? Sort = null, string? GroupBy = null, IReadOnlyList<string>? Columns = null);

/// <summary>
/// Personal saved views of the work item list. Views belong to the signed-in person and are invisible to everyone
/// else, including administrators, so they hold no access of their own: a view's filter runs within the reader's
/// row-level security like any other list request. Like other personal settings, saves are last-write-wins.
/// </summary>
public sealed partial class SavedViewService(ServiceDeskDbContext db, WorkItemService items, ICurrentPerson currentPerson, TimeProvider timeProvider, ILogger<SavedViewService> logger)
{
    private static readonly WorkItemError NoPerson = WorkItemError.Forbidden("Saved views belong to a person; this caller has no person record.");
    private static readonly WorkItemError ViewNotFound = WorkItemError.Missing("Saved view not found.");

    public async Task<IReadOnlyList<SavedViewDto>> ListAsync(CancellationToken cancellationToken)
    {
        if (await OwnerIdAsync(cancellationToken) is not { } owner)
        {
            return [];
        }

        return await db.SavedViews.AsNoTracking()
            .Where(v => v.OwnerId == owner)
            .OrderBy(v => v.Name)
            .Select(v => new SavedViewDto(v.Id, v.Name, v.Filter, v.Search, v.UpdatedAt, v.Sort, v.GroupBy, ListColumns.Split(v.Columns)))
            .ToListAsync(cancellationToken);
    }

    public async Task<WorkItemResult<SavedViewDto>> CreateAsync(SaveViewRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await OwnerIdAsync(cancellationToken) is not { } owner)
        {
            return NoPerson;
        }

        if (await ValidateAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        // Concurrent creates could pass this check together and overshoot by a few; the cap only bounds storage.
        if (await db.SavedViews.CountAsync(v => v.OwnerId == owner, cancellationToken) >= SavedView.MaxPerOwner)
        {
            return WorkItemError.Conflict($"You can save at most {SavedView.MaxPerOwner} views. Delete one first.");
        }

        var now = timeProvider.GetUtcNow();
        var view = new SavedView(OrderedIds.Next(now), owner, request.Name.Trim(), request.Filter, Normalize(request.Search), now, Normalize(request.Sort), Normalize(request.GroupBy), ListColumns.Join(request.Columns));
        db.SavedViews.Add(view);
        if (await SaveAsync(view.Name, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogCreated(logger, view.Id, owner);
        return ToDto(view);
    }

    public async Task<WorkItemResult<SavedViewDto>> UpdateAsync(Guid id, SaveViewRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await OwnerIdAsync(cancellationToken) is not { } owner)
        {
            return NoPerson;
        }

        // Someone else's view is reported as missing so ids can't be probed.
        var view = await db.SavedViews.SingleOrDefaultAsync(v => v.Id == id && v.OwnerId == owner, cancellationToken);
        if (view is null)
        {
            return ViewNotFound;
        }

        if (await ValidateAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        view.Replace(request.Name.Trim(), request.Filter, Normalize(request.Search), Normalize(request.Sort), Normalize(request.GroupBy), ListColumns.Join(request.Columns), timeProvider.GetUtcNow());
        if (await SaveAsync(view.Name, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogUpdated(logger, view.Id, owner);
        return ToDto(view);
    }

    public async Task<WorkItemError?> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await OwnerIdAsync(cancellationToken) is not { } owner)
        {
            return NoPerson;
        }

        var deleted = await db.SavedViews.Where(v => v.Id == id && v.OwnerId == owner).ExecuteDeleteAsync(cancellationToken);
        if (deleted == 0)
        {
            return ViewNotFound;
        }

        LogDeleted(logger, id, owner);
        return null;
    }

    private async Task<WorkItemError?> ValidateAsync(SaveViewRequest request, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > SavedView.NameMaxLength)
        {
            errors["name"] = [$"A name of at most {SavedView.NameMaxLength} characters is required."];
        }

        // The same check the list applies, so a saved view can always be run.
        if (string.IsNullOrWhiteSpace(request.Filter))
        {
            errors["filter"] = ["A JSON Logic filter is required; use true for everything."];
        }
        else if (!WorkItemFilter.TryParse(request.Filter, timeProvider.GetUtcNow(), out _, out var filterError))
        {
            errors["filter"] = [filterError ?? "Invalid filter."];
        }

        if (Normalize(request.Search) is { } search && await items.CheckSearchAsync(search, cancellationToken) is { } searchError)
        {
            errors["search"] = [.. searchError.Errors.Values.SelectMany(m => m)];
        }

        if (!WorkItemSort.TryParse(Normalize(request.Sort), out _))
        {
            errors["sort"] = [$"Sort by {string.Join(", ", WorkItemSort.Fields)}, with '-' in front for descending."];
        }

        if (Normalize(request.GroupBy) is { } groupBy && !WorkItemService.GroupFields.Contains(groupBy, StringComparer.Ordinal))
        {
            errors["groupBy"] = [$"Group by {string.Join(", ", WorkItemService.GroupFields)}."];
        }

        if (ListColumns.Problem(request.Columns) is { } columnsProblem)
        {
            errors["columns"] = [columnsProblem];
        }

        return errors.Count > 0 ? WorkItemError.Invalid(errors) : null;
    }

    private static string? Normalize(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static SavedViewDto ToDto(SavedView view) => new(view.Id, view.Name, view.Filter, view.Search, view.UpdatedAt, view.Sort, view.GroupBy, ListColumns.Split(view.Columns));

    private async Task<Guid?> OwnerIdAsync(CancellationToken cancellationToken) =>
        await currentPerson.GetAsync(cancellationToken) is { Kind: PersonKind.Person } person ? person.Id : null;

    private async Task<WorkItemError?> SaveAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return WorkItemError.Conflict($"You already have a view named '{name}'.");
        }
    }

    [LoggerMessage(EventId = 4090, Level = LogLevel.Information, Message = "Saved view {ViewId} created by {PersonId}")]
    private static partial void LogCreated(ILogger logger, Guid viewId, Guid personId);

    [LoggerMessage(EventId = 4091, Level = LogLevel.Information, Message = "Saved view {ViewId} updated by {PersonId}")]
    private static partial void LogUpdated(ILogger logger, Guid viewId, Guid personId);

    [LoggerMessage(EventId = 4092, Level = LogLevel.Information, Message = "Saved view {ViewId} deleted by {PersonId}")]
    private static partial void LogDeleted(ILogger logger, Guid viewId, Guid personId);
}
