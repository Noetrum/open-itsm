using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Expressions.Queries;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

public sealed partial class WorkItemService
{
    public const int SearchMaxLength = 200;

    /// <summary>The most alternatives ("a -b or c -d") in a search that excludes words, where each one is several full-text searches.</summary>
    internal const int MaxExcludingAlternatives = 5;

    /// <summary>Only the caller's own (<c>watcher:me</c>): who else follows an item isn't for everyone who can read it.</summary>
    private static readonly SearchField WatcherField = new("watcher", SearchFieldKind.Person, "watcher", "watched by");

    /// <summary>What every work item can be searched by, whatever its type. Metadata adds the type, status and each type's own fields.</summary>
    private static readonly SearchField[] CommonSearchFields =
    [
        new("stateCategory", SearchFieldKind.Choice, ["state"],
            [.. Enum.GetNames<StateCategory>().Select(c => new SearchChoice(c, c)), new("open", "Open", [nameof(StateCategory.New), nameof(StateCategory.Active), nameof(StateCategory.Pending)])]),
        new("number", SearchFieldKind.Number, "number"),
        new("title", SearchFieldKind.Text, "title"),
        new("description", SearchFieldKind.Text, "description"),
        new("priority", SearchFieldKind.Number, ["priority"], [.. Enumerable.Range(1, 5).Select(p => new SearchChoice($"{p}", $"P{p}"))]),
        new("assignmentGroupId", SearchFieldKind.Group, "group", "team", "assignment group", "assignmentGroupId"),
        new("assigneeId", SearchFieldKind.Person, "assignee", "assigned to", "assigneeId"),
        new("requesterId", SearchFieldKind.Person, "requester", "requesterId"),
        new("createdById", SearchFieldKind.Person, "created by", "createdById"),
        WatcherField,
        new("createdAt", SearchFieldKind.DateTime, "created", "createdAt"),
        new("updatedAt", SearchFieldKind.DateTime, "updated", "updatedAt"),
        new("resolvedAt", SearchFieldKind.DateTime, "resolved", "resolvedAt"),
        new("closedAt", SearchFieldKind.DateTime, "closed", "closedAt"),
    ];

    /// <summary>Why the list would refuse this search text; null when it wouldn't. Searches nothing.</summary>
    internal async Task<WorkItemError?> CheckSearchAsync(string search, CancellationToken cancellationToken) =>
        (await ApplySearchTextAsync(db.WorkItems, await GetActorAsync(cancellationToken), search, cancellationToken)).Error;

    /// <summary>Applies search text: its conditions on fields (<c>priority:1</c>) as a filter, and its words as <see cref="ApplySearch"/>.</summary>
    private async Task<(IQueryable<WorkItem>? Items, WorkItemError? Error)> ApplySearchTextAsync(
        IQueryable<WorkItem> items, Actor actor, string search, CancellationToken cancellationToken)
    {
        if (search.Length > SearchMaxLength)
        {
            return (null, WorkItemError.Invalid("q", $"Search text must be at most {SearchMaxLength} characters."));
        }

        // Postgres rejects NUL in text, and other control characters never belong in a search.
        if (search.Any(char.IsControl))
        {
            return (null, WorkItemError.Invalid("q", "Search text can't contain control characters."));
        }

        try
        {
            var caller = await currentCaller.GetAsync(cancellationToken);
            var fields = CommonSearchFields.With(await searchFields.ListAsync(BaseFamily.WorkItem, cancellationToken), caller.Permissions.Has(CorePermissions.PeopleRead));
            var parsed = SearchText.Parse(search, fields);
            foreach (var isWatching in parsed.TakeMine(WatcherField))
            {
                var me = actor.PersonId;
                items = items.Where(w => db.Watchers.Any(x => x.WorkItemId == w.Id && x.PersonId == me) == isWatching);
            }

            if (parsed.HasConditions)
            {
                var names = new SearchNames(
                    actor.PersonId,
                    await directory.FindPeopleByNameAsync(parsed.People, cancellationToken),
                    await directory.FindGroupsByNameAsync(parsed.Groups, cancellationToken),
                    IDirectory.MaxNameMatches);
                var now = timeProvider.GetUtcNow();
                items = items.Where(JsonLogicQueryTranslator.ToPredicate(parsed.ToFilter(names, now, caller.TimeZone), WorkItemFilter.Fields, now));
            }

            return (parsed.Words.Length == 0 ? items : ApplySearch(items, actor, parsed.Words), null);
        }
        catch (JsonLogicException ex)
        {
            return (null, WorkItemError.Invalid("q", ex.Message));
        }
    }

    /// <summary>
    /// Narrows <paramref name="items"/> (already limited to what the caller may read) to those matching
    /// <paramref name="text"/> in the title, description or notes, or by number. Internal notes count only
    /// on items where the caller may read internal notes, so a search can't reveal what they say.
    /// </summary>
    /// <exception cref="JsonLogicException">The search would be too much work.</exception>
    private IQueryable<WorkItem> ApplySearch(IQueryable<WorkItem> items, Actor actor, string text)
    {
        var alternatives = TextSearch.Alternatives(text);
        if (alternatives.All(a => a.Unwanted is null))
        {
            var matches = SearchHits(actor, text);
            return items.Where(w => matches.Contains(w.Id));
        }

        if (alternatives.Count > MaxExcludingAlternatives)
        {
            throw new JsonLogicException($"A search that excludes words can have at most {MaxExcludingAlternatives} alternatives separated by 'or'.");
        }

        // The item's own text and each note are searched by themselves. An excluded word may be in any of them, not just in the one
        // with the wanted words, so those items are taken out afterwards.
        IQueryable<Guid>? hits = null;
        foreach (var (wanted, unwanted, unwantedWords) in alternatives)
        {
            var found = wanted is null ? db.WorkItems.Select(w => w.Id) : SearchHits(actor, wanted);
            if (unwanted is not null)
            {
                found = found.Except(SearchHits(actor, unwanted));
            }

            // An item number finds its item, so it leaves it out too.
            var numbers = unwantedWords.Select(ParseNumber).OfType<long>().ToList();
            if (numbers.Count > 0)
            {
                found = found.Except(db.WorkItems.Where(w => numbers.Contains(w.Number)).Select(w => w.Id));
            }

            hits = hits is null ? found : hits.Union(found);
        }

        return items.Where(w => hits!.Contains(w.Id));
    }

    private IQueryable<Guid> SearchHits(Actor actor, string text)
    {
        var internalAccess = WorkItemAccess.Filter(actor, CorePermissions.WorkItemsReadInternal);

        var notes = db.Notes.WhereMatches(db.Database, text);

        var hits = db.WorkItems
            .WhereMatches(db.Database, text)
            .Select(w => w.Id)
            .Union(notes
                .Where(n => n.Visibility == NoteVisibility.Public)
                .Select(n => n.WorkItemId))
            .Union(db.WorkItems
                .Where(internalAccess)
                .Where(w => notes.Any(n => n.WorkItemId == w.Id && n.Visibility == NoteVisibility.Internal))
                .Select(w => w.Id));

        if (ParseNumber(text) is { } number)
        {
            hits = hits.Union(db.WorkItems.Where(w => w.Number == number).Select(w => w.Id));
        }

        return hits;
    }

    /// <summary>Reads "123", "#123", "INC000123" or "INC-123" as a work item number.</summary>
    internal static long? ParseNumber(string text)
    {
        var match = NumberPattern().Match(text);
        return match.Success && long.TryParse(match.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;
    }

    [GeneratedRegex(@"^(?:[A-Za-z]{1,10}-?|#)?0*(\d{1,18})$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();
}
