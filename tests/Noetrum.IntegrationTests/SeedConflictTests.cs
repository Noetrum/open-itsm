using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Persistence;
using Npgsql;

namespace Noetrum.IntegrationTests;

/// <summary>
/// An administrator's value list that takes a key a later release seeds for a built-in list: the upgrade stops
/// before changing anything and names the clash; after the list gets another key, the upgrade goes through.
/// </summary>
public sealed class SeedConflictTests(EmptyPostgresFixture postgres) : IClassFixture<EmptyPostgresFixture>
{
    /// <summary>The last Metadata migration before the ITIL starter lists were seeded.</summary>
    private const string BeforeStarterLists = "20261225191949_ValueListsAndLifecycles";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_upgrade_that_would_seed_a_taken_key_stops_before_changing_anything()
    {
        postgres.SkipIfUnavailable();
        Assert.SkipWhen(PostgresFixture.Provider == DatabaseProvider.SqlServer, "SQL Server's first migration already has the starter lists.");
        var connectionString = postgres.ConnectionString!;
        await using (var old = IntegrationFactory.Create(connectionString).WithSetting("Database:ApplyMigrationsOnStartup", "false"))
        {
            await using var scope = old.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MetadataDbContext>();
            await db.GetService<IMigrator>().MigrateAsync(BeforeStarterLists, Ct);
        }

        var adminList = Guid.NewGuid();
        await ExecuteAsync(connectionString, $"INSERT INTO metadata.value_lists (id, key, name) VALUES ('{adminList}', 'incident_category', 'Our categories')");

        var blocked = Assert.IsType<SeedConflictException>(Innermost(Record.Exception(() =>
        {
            using var upgrade = IntegrationFactory.Create(connectionString);
            upgrade.CreateClient().Dispose();
        })));

        var conflict = Assert.Single(blocked.Conflicts);
        Assert.Equal(("metadata", "value_lists", "key = 'incident_category'", adminList.ToString()), (conflict.Schema, conflict.Table, conflict.Key, conflict.ExistingId));
        Assert.Contains("ItilFieldLists", conflict.Migration, StringComparison.Ordinal);
        Assert.Contains("/rename", blocked.Message, StringComparison.Ordinal);

        // Nothing was migrated: not the Metadata schema, and not modules that would have migrated earlier.
        Assert.Equal(BeforeStarterLists, await ScalarAsync(connectionString, "SELECT max(migration_id) FROM metadata.__ef_migrations_history"));
        Assert.Null(await ScalarAsync(connectionString, "SELECT to_regclass('audit.entries')::text"));

        await ExecuteAsync(connectionString, "UPDATE metadata.value_lists SET key = 'our_categories' WHERE key = 'incident_category'");
        using var upgraded = IntegrationFactory.Create(connectionString);
        upgraded.CreateClient().Dispose();

        Assert.Equal("Our categories", await ScalarAsync(connectionString, "SELECT name FROM metadata.value_lists WHERE key = 'our_categories'"));
        Assert.Equal("Incident categories", await ScalarAsync(connectionString, "SELECT name FROM metadata.value_lists WHERE key = 'incident_category'"));
    }

    private static Exception? Innermost(Exception? exception)
    {
        while (exception is AggregateException or TargetInvocationException && exception.InnerException is not null)
        {
            exception = exception.InnerException;
        }

        return exception;
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<string?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(Ct) as string;
    }
}
