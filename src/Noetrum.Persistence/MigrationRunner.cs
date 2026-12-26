using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Persistence;

internal sealed partial class MigrationRunner(
    IServiceScopeFactory scopeFactory,
    IEnumerable<IModuleDatabase> databases,
    IOptions<DatabaseOptions> options,
    SampleDataRunner sampleData,
    ILogger<MigrationRunner> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.ApplyMigrationsOnStartup)
        {
            LogSkipped(logger);
            if (settings.RunStartupSeeds != true)
            {
                LogSeedsSkipped(logger);
                return;
            }

            await using var checkScope = scopeFactory.CreateAsyncScope();
            foreach (var database in databases)
            {
                if (await database.HasPendingMigrationsAsync(checkScope.ServiceProvider, cancellationToken))
                {
                    // Seeds expect the current schema; they run on a later start, once the deploy step has migrated.
                    LogSeedsWaiting(logger, database.Schema);
                    return;
                }
            }

            await RunSeedsAsync(cancellationToken);
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var ordered = databases.OrderBy(d => d.MigrationOrder).ThenBy(d => d.Schema, StringComparer.Ordinal).ToList();

        // Check every module first, so a clash leaves the whole database as it was rather than half upgraded.
        var conflicts = new List<SeedConflict>();
        foreach (var database in ordered)
        {
            conflicts.AddRange(await database.FindSeedConflictsAsync(scope.ServiceProvider, cancellationToken));
        }

        if (conflicts.Count > 0)
        {
            foreach (var conflict in conflicts)
            {
                LogSeedConflict(logger, conflict.Schema, conflict.Table, conflict.Key, conflict.Migration, conflict.ExistingId);
            }

            throw new SeedConflictException(conflicts);
        }

        foreach (var database in ordered)
        {
            LogMigrating(logger, database.Schema);
            await database.MigrateAsync(scope.ServiceProvider, cancellationToken);
        }

        LogDone(logger);
        if (settings.RunStartupSeeds != false)
        {
            await RunSeedsAsync(cancellationToken);
        }
    }

    private async Task RunSeedsAsync(CancellationToken cancellationToken)
    {
        await using var seedScope = scopeFactory.CreateAsyncScope();
        foreach (var seed in seedScope.ServiceProvider.GetServices<IStartupSeed>())
        {
            LogSeeding(logger, seed.GetType().Name);
            await seed.SeedAsync(cancellationToken);
        }

        // After the seeds, so sample data can use built-in lists and fields.
        await sampleData.RunAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 2000, Level = LogLevel.Information, Message = "Applying migrations for schema {Schema}")]
    private static partial void LogMigrating(ILogger logger, string schema);

    [LoggerMessage(EventId = 2005, Level = LogLevel.Warning, Message = "Startup seeds (built-in values such as the alert_cleared resolution code and approval policy defaults) were skipped. After applying migrations, set Database:RunStartupSeeds=true to add them")]
    private static partial void LogSeedsSkipped(ILogger logger);

    [LoggerMessage(EventId = 2006, Level = LogLevel.Warning, Message = "Startup seeds were skipped: schema {Schema} has pending migrations. They run on the next start after migrating")]
    private static partial void LogSeedsWaiting(ILogger logger, string schema);

    [LoggerMessage(EventId = 2004, Level = LogLevel.Debug, Message = "Running startup seed {Seed}")]
    private static partial void LogSeeding(ILogger logger, string seed);

    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = "Database migrations complete")]
    private static partial void LogDone(ILogger logger);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Critical, Message = "Upgrade blocked: {Schema}.{Table} already has a row with {Key}, which migration {Migration} seeds as a built-in row. Give the existing row {ExistingId} another key, then start again")]
    private static partial void LogSeedConflict(ILogger logger, string schema, string table, string key, string migration, string existingId);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Debug, Message = "Skipping migrations at startup (Database:ApplyMigrationsOnStartup is false)")]
    private static partial void LogSkipped(ILogger logger);
}
