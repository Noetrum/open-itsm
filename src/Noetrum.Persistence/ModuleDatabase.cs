using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Noetrum.Persistence;

/// <summary>A module's database registration, used to run migrations in a defined order.</summary>
public interface IModuleDatabase
{
    string Schema { get; }

    /// <summary>Lower runs first. The audit schema migrates before modules that write to it.</summary>
    int MigrationOrder { get; }

    Task MigrateAsync(IServiceProvider scopedServices, CancellationToken cancellationToken);

    Task<bool> HasPendingMigrationsAsync(IServiceProvider scopedServices, CancellationToken cancellationToken);

    /// <summary>Seed rows of pending migrations that would clash with existing rows; see <see cref="SeedConflicts"/>.</summary>
    Task<IReadOnlyList<SeedConflict>> FindSeedConflictsAsync(IServiceProvider scopedServices, CancellationToken cancellationToken);
}

internal sealed class ModuleDatabase<TContext>(string schema, int migrationOrder) : IModuleDatabase
    where TContext : ModuleDbContext
{
    public string Schema => schema;

    public int MigrationOrder => migrationOrder;

    public Task MigrateAsync(IServiceProvider scopedServices, CancellationToken cancellationToken) =>
        scopedServices.GetRequiredService<TContext>().Database.MigrateAsync(cancellationToken);

    public async Task<bool> HasPendingMigrationsAsync(IServiceProvider scopedServices, CancellationToken cancellationToken) =>
        (await scopedServices.GetRequiredService<TContext>().Database.GetPendingMigrationsAsync(cancellationToken)).Any();

    public Task<IReadOnlyList<SeedConflict>> FindSeedConflictsAsync(IServiceProvider scopedServices, CancellationToken cancellationToken) =>
        SeedConflicts.FindAsync(scopedServices.GetRequiredService<TContext>(), cancellationToken);
}
