using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Persistence;

internal sealed partial class MigrationRunner(
    IServiceScopeFactory scopeFactory,
    IEnumerable<IModuleDatabase> databases,
    IOptions<DatabaseOptions> options,
    ILogger<MigrationRunner> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.ApplyMigrationsOnStartup)
        {
            LogSkipped(logger);
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        foreach (var database in databases.OrderBy(d => d.MigrationOrder).ThenBy(d => d.Schema, StringComparer.Ordinal))
        {
            LogMigrating(logger, database.Schema);
            await database.MigrateAsync(scope.ServiceProvider, cancellationToken);
        }

        LogDone(logger);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 2000, Level = LogLevel.Information, Message = "Applying migrations for schema {Schema}")]
    private static partial void LogMigrating(ILogger logger, string schema);

    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = "Database migrations complete")]
    private static partial void LogDone(ILogger logger);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Debug, Message = "Skipping migrations at startup (Database:ApplyMigrationsOnStartup is false)")]
    private static partial void LogSkipped(ILogger logger);
}
