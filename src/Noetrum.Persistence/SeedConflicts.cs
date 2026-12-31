using System.Data.Common;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Noetrum.Persistence;

/// <summary>
/// A row a pending migration would seed whose unique key is already taken by an existing row, typically a value
/// an administrator created before a release started shipping a built-in one with the same key.
/// </summary>
public sealed record SeedConflict(string Migration, string Schema, string Table, string Key, string ExistingId)
{
    public override string ToString() =>
        $"{Schema}.{Table}: {Key} (seeded by migration {Migration}) is already used by the existing row {ExistingId}";
}

/// <summary>Thrown at startup, before any migration runs, when pending seed data clashes with existing rows.</summary>
public sealed class SeedConflictException : Exception
{
    public SeedConflictException()
        : this([])
    {
    }

    public SeedConflictException(string message)
        : base(message)
    {
        Conflicts = [];
    }

    public SeedConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
        Conflicts = [];
    }

    public SeedConflictException(IReadOnlyList<SeedConflict> conflicts)
        : base(Describe(conflicts))
    {
        Conflicts = conflicts;
    }

    public IReadOnlyList<SeedConflict> Conflicts { get; }

    private static string Describe(IReadOnlyList<SeedConflict> conflicts) =>
        "The upgrade stopped before changing the database: this release adds built-in rows whose keys are already "
        + "in use. Nothing was changed, so the previous version still runs: start it, give the existing rows other "
        + "keys (for value lists, POST /api/v1/lists/{key}/rename), then upgrade again. Conflicts: "
        + string.Join("; ", conflicts) + ".";
}

/// <summary>
/// Reads the seed data (<c>InsertData</c>) of a context's pending migrations and finds rows that would violate a
/// unique index of a table that already exists. Running this before migrating turns a failure halfway through an
/// upgrade into a clear message with nothing changed.
/// </summary>
internal static class SeedConflicts
{
    public static async Task<IReadOnlyList<SeedConflict>> FindAsync(DbContext context, CancellationToken cancellationToken)
    {
        var pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        if (pending.Count == 0)
        {
            return [];
        }

        var migrations = context.GetService<IMigrationsAssembly>();
        var provider = context.Database.ProviderName ?? throw new InvalidOperationException("The context has no database provider.");
        var defaultSchema = context.GetService<IDesignTimeModel>().Model.GetDefaultSchema();
        var conflicts = new List<SeedConflict>();
        var createdByPending = new HashSet<(string?, string)>();

        var connection = context.Database.GetDbConnection();
        await context.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            foreach (var (id, type) in migrations.Migrations.Where(m => pending.Contains(m.Key)).OrderBy(m => m.Key, StringComparer.Ordinal))
            {
                var migration = migrations.CreateMigration(type, provider);
                foreach (var operation in migration.UpOperations)
                {
                    if (operation is CreateTableOperation create)
                    {
                        createdByPending.Add((create.Schema ?? defaultSchema, create.Name));
                    }
                    else if (operation is InsertDataOperation insert && migration.TargetModel is { } model)
                    {
                        var schema = insert.Schema ?? defaultSchema;

                        // A table this upgrade creates starts empty, so only its own seed rows could clash: a bug the tests catch.
                        if (!createdByPending.Contains((schema, insert.Table)) && await TableExistsAsync(connection, schema, insert.Table, cancellationToken))
                        {
                            conflicts.AddRange(await FindAsync(connection, model, id, schema, insert, cancellationToken));
                        }
                    }
                }
            }
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }

        return conflicts;
    }

    private static async Task<IReadOnlyList<SeedConflict>> FindAsync(
        DbConnection connection, IModel model, string migration, string? schema, InsertDataOperation insert, CancellationToken cancellationToken)
    {
        var table = StoreObjectIdentifier.Table(insert.Table, schema);
        var entity = model.GetEntityTypes().FirstOrDefault(e => e.GetTableName() == insert.Table && e.GetSchema() == schema);
        var primaryKey = entity?.FindPrimaryKey();
        if (entity is null || primaryKey is null)
        {
            return [];
        }

        var keyColumns = ColumnIndexes(primaryKey.Properties, table, insert.Columns);
        if (keyColumns is null)
        {
            return [];
        }

        var conflicts = new List<SeedConflict>();

        // Filtered indexes apply only to some rows; skipping them can miss a clash but never reports a false one.
        foreach (var index in entity.GetIndexes().Where(i => i.IsUnique && i.GetFilter() is null))
        {
            if (ColumnIndexes(index.Properties, table, insert.Columns) is not { } uniqueColumns)
            {
                continue;
            }

            for (var row = 0; row < insert.Values.GetLength(0); row++)
            {
                var seededId = Join(keyColumns.Select(c => insert.Values[row, c]));
                var existingId = await FindExistingAsync(connection, schema, insert.Table, insert.Columns, keyColumns, uniqueColumns, insert.Values, row, cancellationToken);
                if (existingId is not null && existingId != seededId)
                {
                    var key = string.Join(", ", uniqueColumns.Select(c => $"{insert.Columns[c]} = '{insert.Values[row, c]}'"));
                    conflicts.Add(new SeedConflict(migration, schema ?? "public", insert.Table, key, existingId));
                }
            }
        }

        return conflicts;
    }

    private static int[]? ColumnIndexes(IEnumerable<IProperty> properties, StoreObjectIdentifier table, string[] columns)
    {
        var indexes = new List<int>();
        foreach (var property in properties)
        {
            var index = Array.IndexOf(columns, property.GetColumnName(table));
            if (index < 0)
            {
                return null;
            }

            indexes.Add(index);
        }

        return [.. indexes];
    }

    private static async Task<bool> TableExistsAsync(DbConnection connection, string? schema, string table, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = connection is SqlConnection
            ? "SELECT CASE WHEN OBJECT_ID(@name, 'U') IS NULL THEN 0 ELSE 1 END"
            : "SELECT CASE WHEN to_regclass(@name) IS NULL THEN 0 ELSE 1 END";
        AddParameter(command, "name", schema is null ? Quote(table) : $"{Quote(schema)}.{Quote(table)}");
        return await command.ExecuteScalarAsync(cancellationToken) is 1;
    }

    private static async Task<string?> FindExistingAsync(
        DbConnection connection, string? schema, string table, string[] columns, int[] keyColumns, int[] uniqueColumns, object?[,] values, int row,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();

        // Identifiers come from the compiled migration, never from users; they are quoted all the same.
        var conditions = uniqueColumns.Select((c, i) => values[row, c] is null ? $"{Quote(columns[c])} IS NULL" : $"{Quote(columns[c])} = @p{i}");
        var (top, limit) = connection is SqlConnection ? ("TOP (1) ", "") : ("", " LIMIT 1");
        var ids = string.Join(", ", keyColumns.Select(c => Quote(columns[c])));
        command.CommandText = $"SELECT {top}{ids} FROM {(schema is null ? "" : Quote(schema) + ".")}{Quote(table)} WHERE {string.Join(" AND ", conditions)}{limit}";
        for (var i = 0; i < uniqueColumns.Length; i++)
        {
            if (values[row, uniqueColumns[i]] is { } value)
            {
                AddParameter(command, $"p{i}", value);
            }
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Join(Enumerable.Range(0, reader.FieldCount).Select(reader.GetValue)) : null;
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static string Join(IEnumerable<object?> values) =>
        string.Join("|", values.Select(v => v switch
        {
            null => "",
            Guid g => g.ToString("D"),
            // How SQL Server holds ids; see BigEndianGuidConverter.
            byte[] { Length: 16 } id => new Guid(id, bigEndian: true).ToString("D"),
            byte[] bytes => Convert.ToHexString(bytes),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => v.ToString(),
        }));

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}
