using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Noetrum.Modules.Metadata.Data;

namespace Noetrum.Modules.Metadata.Tests;

/// <summary>
/// Guards the upgrade path for built-in lists. A list key an administrator already uses can be renamed out of the
/// way (and the startup check says so), but a value key can't: records store value keys. So migrations seed values
/// only into lists they create themselves. To add a value to a list an earlier release seeded, add it at startup
/// and skip keys that are already there, adopting the administrator's value.
/// </summary>
public sealed class SeedMigrationTests
{
    [Fact]
    public void Migrations_seed_values_only_into_lists_they_create()
    {
        var migrations = typeof(MetadataDbContext).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(Migration)) && t.GetCustomAttribute<MigrationAttribute>() is not null)
            .Select(t => (Id: t.GetCustomAttribute<MigrationAttribute>()!.Id, Migration: (Migration)Activator.CreateInstance(t)!))
            .ToList();
        Assert.Contains(migrations, m => m.Migration.UpOperations.OfType<InsertDataOperation>().Any(i => i.Table == "value_list_items"));

        var strays = new List<string>();
        foreach (var (id, migration) in migrations)
        {
            var inserts = migration.UpOperations.OfType<InsertDataOperation>().ToList();
            var lists = inserts.Where(i => i.Table == "value_lists").SelectMany(i => Column(i, "id")).ToHashSet();
            strays.AddRange(inserts.Where(i => i.Table == "value_list_items")
                .SelectMany(i => Column(i, "list_id").Zip(Column(i, "key"), (list, key) => (list, key)))
                .Where(item => !lists.Contains(item.list))
                .Select(item => $"{id}: value '{item.key}' in list {item.list}"));
        }

        Assert.True(strays.Count == 0, "Seeded values for lists created by an earlier migration: " + string.Join("; ", strays));
    }

    private static IEnumerable<object?> Column(InsertDataOperation insert, string column)
    {
        var index = Array.IndexOf(insert.Columns, column);
        Assert.True(index >= 0, $"{insert.Table} insert has no {column} column");
        return Enumerable.Range(0, insert.Values.GetLength(0)).Select(row => insert.Values[row, index]);
    }
}
