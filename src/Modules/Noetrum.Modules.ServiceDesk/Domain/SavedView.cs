namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>
/// A named work item list filter saved by one person for themselves. Running a view is listing work items with its
/// filter, so it never shows more than the owner can read anyway.
/// </summary>
public sealed class SavedView
{
    public const int NameMaxLength = 100;
    public const int MaxPerOwner = 50;

    public SavedView(Guid id, Guid ownerId, string name, string filter, string? search, DateTimeOffset createdAt)
    {
        Id = id;
        OwnerId = ownerId;
        Name = name;
        Filter = filter;
        Search = search;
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

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public void Replace(string name, string filter, string? search, DateTimeOffset now)
    {
        Name = name;
        Filter = filter;
        Search = search;
        UpdatedAt = now;
    }
}
