namespace Noetrum.Modules.ServiceDesk.Contracts;

/// <param name="UpdatedAt">When the item last changed, so callers can tell whether they've already acted on this state.</param>
public sealed record WorkItemMatch(Guid Id, DateTimeOffset UpdatedAt);

/// <summary>
/// Finds work items with the work item list's JSON Logic filter, for background work such as scheduled automation.
/// It ignores row-level scope, so callers must not show what it finds to anyone who couldn't read the items, and it
/// only offers operational fields (state, priority, type, assignment, dates, ITIL codes): not titles or the people
/// a ticket is for.
/// </summary>
public interface IWorkItemFinder
{
    /// <summary>Why the filter can't be used (unknown field or operator, bad literal), or null when it can.</summary>
    string? Validate(string filter);

    /// <summary>
    /// Items of exactly these types that match the filter now, least recently changed first. Relative times
    /// (<c>ago</c>, <c>fromNow</c>) are resolved against the current time.
    /// </summary>
    /// <param name="onlyId">Check just this item.</param>
    /// <param name="after">Resume after this match (keyset paging): only items changed later, or at the same time with a greater id.</param>
    Task<IReadOnlyList<WorkItemMatch>> FindAsync(
        IReadOnlyCollection<string> typeKeys, string filter, int limit, Guid? onlyId, WorkItemMatch? after, CancellationToken cancellationToken);
}
