using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace Noetrum.Persistence;

/// <summary>The database servers Noetrum can run on.</summary>
public enum DatabaseProvider
{
    PostgreSql,

    /// <summary>SQL Server 2022 or later, with its Full-Text Search feature.</summary>
    SqlServer,
}

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Name under <c>ConnectionStrings</c> (also what .NET Aspire injects).</summary>
    public const string ConnectionStringName = "noetrum";

    /// <summary>The kind of server the connection string points to.</summary>
    [EnumDataType(typeof(DatabaseProvider))]
    public DatabaseProvider Provider { get; set; } = DatabaseProvider.PostgreSql;

    [Required]
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>Apply pending migrations at startup. Convenient for development; prefer a deploy step in production.</summary>
    public bool ApplyMigrationsOnStartup { get; set; }

    /// <summary>
    /// Add built-in rows migrations can't seed (<see cref="IStartupSeed"/>) at startup. Unset, this follows
    /// <see cref="ApplyMigrationsOnStartup"/>. Set it when migrations are applied by a deploy step: seeds then run
    /// once no migration is pending.
    /// </summary>
    public bool? RunStartupSeeds { get; set; }

    /// <summary>A new, closed connection to the database, for work outside a module's context.</summary>
    public DbConnection CreateConnection() => Provider switch
    {
        DatabaseProvider.SqlServer => new SqlConnection(ConnectionString),
        _ => new NpgsqlConnection(ConnectionString),
    };
}
