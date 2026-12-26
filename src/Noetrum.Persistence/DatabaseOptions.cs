using System.ComponentModel.DataAnnotations;

namespace Noetrum.Persistence;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Name under <c>ConnectionStrings</c> (also what .NET Aspire injects).</summary>
    public const string ConnectionStringName = "noetrum";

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
}
