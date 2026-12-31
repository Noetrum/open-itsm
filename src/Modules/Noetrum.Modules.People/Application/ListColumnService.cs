using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Data;
using Noetrum.Modules.People.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.People.Application;

/// <summary>The columns of each list, as field paths in order; null when nobody chose any.</summary>
public sealed record ListColumnsDto(IReadOnlyList<string>? WorkItems, IReadOnlyList<string>? ConfigurationItems);

/// <summary>The columns the caller chose for each list, as field paths in order; null for the default ones.</summary>
/// <param name="Defaults">What administrators chose for everyone who chose none; null for the ones that come with the web app.</param>
public sealed record MyListColumnsDto(IReadOnlyList<string>? WorkItems, IReadOnlyList<string>? ConfigurationItems, ListColumnsDto Defaults);

/// <param name="Columns">Field paths in order, at most 30; null or empty goes back to the default columns.</param>
public sealed record ChooseListColumnsRequest(IReadOnlyList<string>? Columns);

/// <summary>Each person's own columns, and the default ones for the rest. They only shape the web app's lists and give no access. Saves are last-write-wins.</summary>
public sealed partial class ListColumnService(PeopleDbContext db, ICurrentPerson currentPerson, ILogger<ListColumnService> logger)
{
    public async Task<MyListColumnsDto> GetAsync(CancellationToken cancellationToken) => await ReadAsync((await currentPerson.GetAsync(cancellationToken))?.Id, cancellationToken);

    /// <summary>Changes the columns of everyone who hasn't chosen their own.</summary>
    public async Task<PeopleResult<ListColumnsDto>> ChooseDefaultAsync(ListKind list, ChooseListColumnsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Check(list, request) is { } invalid)
        {
            return invalid;
        }

        var columns = ListColumns.Join(request.Columns);
        try
        {
            await SaveDefaultAsync(list, columns, cancellationToken);
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.IsUniqueViolation())
        {
            // Someone else saved the first choice, or took it back, in the meantime; this one is later.
            db.ChangeTracker.Clear();
            await SaveDefaultAsync(list, columns, cancellationToken);
        }

        LogDefaultChosen(logger, request.Columns?.Count ?? 0, list);
        return await ReadDefaultsAsync(cancellationToken);
    }

    /// <summary>Through the change tracker, so the audit log has it.</summary>
    private async Task SaveDefaultAsync(ListKind list, string? columns, CancellationToken cancellationToken)
    {
        var saved = await db.ListColumnDefaults.SingleOrDefaultAsync(c => c.List == list, cancellationToken);
        if (saved is not null && columns is not null)
        {
            saved.Choose(columns);
        }
        else if (saved is not null)
        {
            db.ListColumnDefaults.Remove(saved);
        }
        else if (columns is not null)
        {
            db.ListColumnDefaults.Add(new ListColumnDefault(list, columns));
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<PeopleResult<MyListColumnsDto>> ChooseAsync(ListKind list, ChooseListColumnsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await currentPerson.GetAsync(cancellationToken) is not { Kind: PersonKind.Person } me)
        {
            return PeopleError.Forbidden("Columns belong to a person; this caller has no person record.");
        }

        if (Check(list, request) is { } invalid)
        {
            return invalid;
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

    /// <summary>The address can hold any number as the list, and each one would be saved as a row of its own.</summary>
    private static PeopleError? Check(ListKind list, ChooseListColumnsRequest request)
    {
        if (!Enum.IsDefined(list))
        {
            return PeopleError.Invalid("list", $"Choose one of {string.Join(", ", Enum.GetNames<ListKind>())}.");
        }

        return ListColumns.Problem(request.Columns) is { } problem ? PeopleError.Invalid("columns", problem) : null;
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

    private async Task<MyListColumnsDto> ReadAsync(Guid? personId, CancellationToken cancellationToken)
    {
        var chosen = await db.ListColumnChoices.AsNoTracking().Where(c => c.PersonId == personId).ToDictionaryAsync(c => c.List, c => c.Columns, cancellationToken);
        var mine = ToDto(chosen);
        return new MyListColumnsDto(mine.WorkItems, mine.ConfigurationItems, await ReadDefaultsAsync(cancellationToken));
    }

    private async Task<ListColumnsDto> ReadDefaultsAsync(CancellationToken cancellationToken) =>
        ToDto(await db.ListColumnDefaults.AsNoTracking().ToDictionaryAsync(c => c.List, c => c.Columns, cancellationToken));

    private static ListColumnsDto ToDto(Dictionary<ListKind, string> columns) =>
        new(ListColumns.Split(columns.GetValueOrDefault(ListKind.WorkItems)), ListColumns.Split(columns.GetValueOrDefault(ListKind.ConfigurationItems)));

    [LoggerMessage(EventId = 5205, Level = LogLevel.Information, Message = "Person {PersonId} chose {ColumnCount} columns for the {List} list")]
    private static partial void LogChosen(ILogger logger, Guid personId, int columnCount, ListKind list);

    [LoggerMessage(EventId = 5206, Level = LogLevel.Information, Message = "Set {ColumnCount} default columns for the {List} list")]
    private static partial void LogDefaultChosen(ILogger logger, int columnCount, ListKind list);
}
