using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Persistence;
using Npgsql;

namespace Noetrum.Modules.Metadata.Data;

/// <summary>
/// Built-in values added to lists an earlier release seeded. Migrations can't add these (records store value keys,
/// so a clash with an administrator's value couldn't be renamed away), so each is added at startup only when the
/// list has no value with that key; an existing one, even deactivated, is the administrator's and is left alone.
/// </summary>
internal sealed partial class ValueListAdditions(MetadataDbContext db, TypeRegistry registry, ILogger<ValueListAdditions> logger) : IStartupSeed
{
    internal sealed record Addition(string ListKey, string Key, string Label);

    internal static readonly Addition[] All =
    [
        // The default resolution code when a monitoring alert clears.
        new(CoreTypeFields.Lists.IncidentResolution, ResolutionCodes.AlertCleared, "Alert cleared"),
    ];

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var added = 0;
        foreach (var addition in All)
        {
            var list = await db.ValueLists.Include(l => l.Items).SingleOrDefaultAsync(l => l.Key == addition.ListKey, cancellationToken);
            if (list is null)
            {
                LogListMissing(logger, addition.ListKey, addition.Key);
                continue;
            }

            if (list.Items.Any(i => i.Key == addition.Key))
            {
                continue;
            }

            list.Items.Add(new ValueListItem(Guid.NewGuid(), list.Id, addition.Key, addition.Label)
            {
                SortOrder = list.Items.Count == 0 ? 0 : list.Items.Max(i => i.SortOrder) + 1,
            });

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                added++;
                LogAdded(logger, addition.ListKey, addition.Key);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Another instance starting at the same time added it first.
                db.ChangeTracker.Clear();
                LogAddedElsewhere(logger, addition.ListKey, addition.Key);
            }
        }

        if (added > 0)
        {
            registry.Invalidate();
        }
    }

    [LoggerMessage(EventId = 3240, Level = LogLevel.Information, Message = "Added built-in value {Key} to list {ListKey}")]
    private static partial void LogAdded(ILogger logger, string listKey, string key);

    [LoggerMessage(EventId = 3241, Level = LogLevel.Information, Message = "Built-in value {Key} in list {ListKey} was added by another instance")]
    private static partial void LogAddedElsewhere(ILogger logger, string listKey, string key);

    [LoggerMessage(EventId = 3242, Level = LogLevel.Warning, Message = "List {ListKey} is missing, so built-in value {Key} wasn't added")]
    private static partial void LogListMissing(ILogger logger, string listKey, string key);
}
