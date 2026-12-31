using Microsoft.EntityFrameworkCore.Migrations;

namespace Noetrum.Migrations.SqlServer;

/// <summary>Full-text indexes for <c>TextSearch</c>. SQL Server fills them in the background, so new text is found a moment after it's saved.</summary>
internal static class FullText
{
    /// <summary>
    /// Creates a catalog named after the schema, for its tables' indexes. It ignores case but not accents. SQL Server
    /// can't do this in a transaction, so run it in a migration of its own.
    /// </summary>
    public static void CreateFullTextCatalog(this MigrationBuilder migration, string schema)
    {
        migration.Sql(
            "IF ISNULL(FULLTEXTSERVICEPROPERTY('IsFullTextInstalled'), 0) = 0 THROW 50000, 'Noetrum needs the Full-Text Search feature of SQL Server. Install it, then start again.', 1;");
        migration.Sql($"CREATE FULLTEXT CATALOG {schema}_search WITH ACCENT_SENSITIVITY = ON;", suppressTransaction: true);
    }

    /// <summary>Indexes columns with the neutral word breaker and no ignored words, so every language works the same.</summary>
    public static void CreateFullTextIndex(this MigrationBuilder migration, string schema, string table, params string[] columns) =>
        migration.Sql(
            $"CREATE FULLTEXT INDEX ON {schema}.{table} ({string.Join(", ", columns.Select(c => $"{c} LANGUAGE 0"))}) KEY INDEX pk_{table} ON {schema}_search WITH CHANGE_TRACKING AUTO, STOPLIST = OFF;",
            suppressTransaction: true);

    public static void DropFullTextIndex(this MigrationBuilder migration, string schema, string table) =>
        migration.Sql($"DROP FULLTEXT INDEX ON {schema}.{table};", suppressTransaction: true);

    public static void DropFullTextCatalog(this MigrationBuilder migration, string schema) =>
        migration.Sql($"DROP FULLTEXT CATALOG {schema}_search;", suppressTransaction: true);
}
