namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>
/// A named work item list filter saved by one person for themselves. Running a view is listing work items with its
/// filter, so it never shows more than the owner can read anyway.
/// </summary>
public sealed class SavedView
{
    public const int NameMaxLength = 100;
    public const int MaxPerOwner = 50;

    /// <summary>Room for the name of any field the list can be sorted or grouped by.</summary>
    public const int FieldMaxLength = 64;

    public SavedView(Guid id, Guid ownerId, string name, string filter, string? search, DateTimeOffset createdAt, string? sort = null, string? groupBy = null, string? columns = null)
    {
        Id = id;
        OwnerId = ownerId;
        Name = name;
        Filter = filter;
        Search = search;
        Sort = sort;
        GroupBy = groupBy;
        Columns = columns;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private init; }

    /// <summary>The person who saved the view; only they can see or change it.</summary>
    public Guid OwnerId { get; private init; }

    public string Name { get; private set; }

    /// <summary>JSON Logic over the work item list's filter fields.</summary>
    public string Filter { get; private set; }

    /// <summary>Optional text search run with the filter.</summary>
    public string? Search { get; private set; }

    /// <summary>The list's sort field, with <c>-</c> in front for descending; null for the default order.</summary>
    public string? Sort { get; private set; }

    /// <summary>The field the list is grouped by, if any.</summary>
    public string? GroupBy { get; private set; }

    /// <summary>The view's own columns, separated by commas; null to show the owner's usual ones.</summary>
    public string? Columns { get; private set; }

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public void Replace(string name, string filter, string? search, string? sort, string? groupBy, string? columns, DateTimeOffset now)
    {
        Name = name;
        Filter = filter;
        Search = search;
        Sort = sort;
        GroupBy = groupBy;
        Columns = columns;
        UpdatedAt = now;
    }
}
