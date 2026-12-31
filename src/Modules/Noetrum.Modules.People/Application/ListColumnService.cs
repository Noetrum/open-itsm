using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Data;
using Noetrum.Modules.People.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.People.Application;

/// <summary>The columns the caller chose for each list, as field paths in order; null for the default ones.</summary>
public sealed record ListColumnsDto(IReadOnlyList<string>? WorkItems, IReadOnlyList<string>? ConfigurationItems);

/// <param name="Columns">Field paths in order, at most 30; null or empty goes back to the default columns.</param>
public sealed record ChooseListColumnsRequest(IReadOnlyList<string>? Columns);

/// <summary>Each person's own columns. They only shape the web app's lists and give no access. Saves are last-write-wins.</summary>
public sealed partial class ListColumnService(PeopleDbContext db, ICurrentPerson currentPerson, ILogger<ListColumnService> logger)
{
    public async Task<ListColumnsDto> GetAsync(CancellationToken cancellationToken) =>
        await currentPerson.GetAsync(cancellationToken) is { } me ? await ReadAsync(me.Id, cancellationToken) : new ListColumnsDto(null, null);

    public async Task<PeopleResult<ListColumnsDto>> ChooseAsync(ListKind list, ChooseListColumnsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await currentPerson.GetAsync(cancellationToken) is not { Kind: PersonKind.Person } me)
        {
            return PeopleError.Forbidden("Columns belong to a person; this caller has no person record.");
        }

        if (ListColumns.Problem(request.Columns) is { } problem)
        {
            return PeopleError.Invalid("columns", problem);
        }

        var mine = db.ListColumnChoices.Where(c => c.PersonId == me.Id && c.List == list);
        if (ListColumns.Join(request.Columns) is not { } columns)
        {
            await mine.ExecuteDeleteAsync(cancellationToken);
        }
        else if (await mine.ExecuteUpdateAsync(s => s.SetProperty(c => c.Columns, columns), cancellationToken) == 0)
        {
            await AddAsync(new ListColumnChoice(me.Id, list, columns), mine, cancellationToken);
        }

        LogChosen(logger, me.Id, request.Columns?.Count ?? 0, list);
        return await ReadAsync(me.Id, cancellationToken);
    }

    private async Task AddAsync(ListColumnChoice choice, IQueryable<ListColumnChoice> mine, CancellationToken cancellationToken)
    {
        try
        {
            db.ListColumnChoices.Add(choice);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Another tab saved the first choice in the meantime; this one is later.
            db.ChangeTracker.Clear();
            await mine.ExecuteUpdateAsync(s => s.SetProperty(c => c.Columns, choice.Columns), cancellationToken);
        }
    }

    private async Task<ListColumnsDto> ReadAsync(Guid personId, CancellationToken cancellationToken)
    {
        var chosen = await db.ListColumnChoices.AsNoTracking().Where(c => c.PersonId == personId).ToDictionaryAsync(c => c.List, c => c.Columns, cancellationToken);
        return new ListColumnsDto(ListColumns.Split(chosen.GetValueOrDefault(ListKind.WorkItems)), ListColumns.Split(chosen.GetValueOrDefault(ListKind.ConfigurationItems)));
    }

    [LoggerMessage(EventId = 5205, Level = LogLevel.Information, Message = "Person {PersonId} chose {ColumnCount} columns for the {List} list")]
    private static partial void LogChosen(ILogger logger, Guid personId, int columnCount, ListKind list);
}
