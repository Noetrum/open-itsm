using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Data;

namespace Noetrum.Modules.People.Application;

/// <summary>Checks on who may manage whom, shared by administrators' changes and directory syncs.</summary>
internal static class ReportingLines
{
    /// <summary>How far up a reporting line is followed.</summary>
    public const int MaxLevels = 50;

    /// <summary>Why <paramref name="managerId"/> can't manage this person, or null. Follows the line up to refuse a loop.</summary>
    public static async Task<string?> ProblemAsync(PeopleDbContext db, Guid personId, Guid managerId, CancellationToken cancellationToken)
    {
        if (managerId == personId)
        {
            return "Someone can't be their own manager.";
        }

        if (!await db.Persons.AnyAsync(p => p.Id == managerId && p.IsActive && p.Kind == PersonKind.Person, cancellationToken))
        {
            return "The manager must be an active person.";
        }

        var next = (Guid?)managerId;
        for (var level = 0; next is { } current; level++)
        {
            if (level >= MaxLevels)
            {
                return $"The reporting line above that manager is longer than {MaxLevels} levels.";
            }

            next = await db.Persons.Where(p => p.Id == current).Select(p => p.ManagerId).SingleOrDefaultAsync(cancellationToken);
            if (next == personId)
            {
                return "That person reports to this one, directly or through others, so it would make a loop.";
            }
        }

        return null;
    }
}
