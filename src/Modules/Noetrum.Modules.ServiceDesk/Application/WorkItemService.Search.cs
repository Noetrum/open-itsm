using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.ServiceDesk.Application;

public sealed partial class WorkItemService
{
    public const int SearchMaxLength = 200;

    /// <summary>
    /// Narrows <paramref name="items"/> (already limited to what the caller may read) to those matching
    /// <paramref name="text"/> in the title, description or notes, or by number. Internal notes count only
    /// on items where the caller may read internal notes, so a search can't reveal what they say.
    /// </summary>
    private IQueryable<WorkItem> ApplySearch(IQueryable<WorkItem> items, Actor actor, string text)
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

        return items.Where(w => hits.Contains(w.Id));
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
