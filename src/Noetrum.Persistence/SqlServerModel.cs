using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using NpgsqlTypes;

namespace Noetrum.Persistence;

/// <summary>
/// Adapts a module's model, which is written for PostgreSQL, to SQL Server. Modules describe their tables once; what
/// SQL Server does differently is handled here rather than in each of them.
/// </summary>
internal static class SqlServerModel
{
    /// <summary>
    /// Compares text by code point, as PostgreSQL's equality does. SQL Server's default ignores case, which would make
    /// different sign-in subjects or keys equal.
    /// </summary>
    public const string Collation = "Latin1_General_100_BIN2";

    /// <summary>
    /// For text people read in sorted lists: dictionary order, so "apple" comes before "Zebra". Case and accents still
    /// tell values apart.
    /// </summary>
    public const string SortedCollation = "Latin1_General_100_CS_AS_KS_WS_SC";

    public static readonly IReadOnlySet<string> SortedProperties = new HashSet<string>(["Name", "Title", "DisplayName", SortName], StringComparer.Ordinal);

    /// <summary>A copy of <c>Name</c> to sort by. Where there is one, <c>Name</c> compares by code point, so no two names are mistaken for one.</summary>
    public const string SortName = "SortName";

    public static void Configure(ModelConfigurationBuilder builder)
    {
        builder.Properties<Guid>().HaveConversion<BigEndianGuidConverter>().HaveColumnType("binary(16)");

        // As ticks: the time type is a time of day, and an SLA target can be days.
        builder.Properties<TimeSpan>().HaveConversion<TimeSpanToTicksConverter>().HaveColumnType("bigint");
        builder.Properties<string>().UseCollation(Collation);
        builder.IgnoreAny<NpgsqlTsVector>();
        builder.Conventions.Add(_ => new SqlServerModelConvention());
    }
}

internal sealed partial class SqlServerModelConvention : IModelFinalizingConvention
{
    /// <summary>Check constraints whose PostgreSQL text SQL Server can't run: it can't compare conditions with each other.</summary>
    private static readonly Dictionary<string, string> CheckConstraints = new(StringComparer.Ordinal)
    {
        ["(person_id IS NULL) <> (group_id IS NULL)"] =
            "(person_id IS NULL AND group_id IS NOT NULL) OR (person_id IS NOT NULL AND group_id IS NULL)",
    };

    public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
    {
        var model = (IMutableModel)modelBuilder.Metadata;
        foreach (var version in RowVersions.In(modelBuilder.Metadata))
        {
            version.SetProviderClrType(typeof(byte[]));
            version.SetColumnType("rowversion");
        }

        foreach (var entity in model.GetEntityTypes())
        {
            foreach (var property in entity.GetDeclaredProperties())
            {
                if (property.ClrType == typeof(string) && SqlServerModel.SortedProperties.Contains(property.Name)
                    && !(property.Name == "Name" && entity.FindProperty(SqlServerModel.SortName) is not null))
                {
                    property.SetCollation(SqlServerModel.SortedCollation);
                }

                if (property.GetColumnType() is "jsonb")
                {
                    property.SetColumnType("nvarchar(max)");
                    if (property.ClrType == typeof(JsonObject) && property.GetValueConverter() is null)
                    {
                        // Npgsql stores these without help.
                        JsonObjectPropertyExtensions.Convert(property);
                    }
                }

                if (NpgsqlPropertyExtensions.GetValueGenerationStrategy(property) is NpgsqlValueGenerationStrategy.IdentityAlwaysColumn)
                {
                    property.ValueGenerated = ValueGenerated.OnAdd;
                    SqlServerPropertyExtensions.SetValueGenerationStrategy(property, SqlServerValueGenerationStrategy.IdentityColumn);
                }

                if (property.GetDefaultValueSql() is { } sql)
                {
                    property.SetDefaultValueSql(DefaultValue(property, sql));
                }
            }

            foreach (var index in entity.GetDeclaredIndexes().ToList())
            {
                if (index.GetMethod() is not null)
                {
                    // GIN indexes, over JSON or search text, have no counterpart.
                    entity.RemoveIndex(index);
                }
                else if (index.GetFilter() is { } filter)
                {
                    index.SetFilter(Filter(index, filter));
                }
            }

            // SQL Server refuses a table that a delete could reach by two paths, or a row's link to its own table that a
            // delete would change. The first link keeps its behaviour. EF applies the others to rows it has loaded, and
            // for the rest the database refuses the delete rather than leaving a broken link.
            foreach (var links in entity.GetDeclaredForeignKeys().Where(k => k.DeleteBehavior is DeleteBehavior.Cascade or DeleteBehavior.SetNull).GroupBy(k => k.PrincipalEntityType).ToList())
            {
                foreach (var link in links.OrderBy(k => k.DeleteBehavior == DeleteBehavior.Cascade ? 0 : 1).Skip(links.Key == entity ? 0 : 1))
                {
                    link.DeleteBehavior = link.DeleteBehavior == DeleteBehavior.Cascade ? DeleteBehavior.ClientCascade : DeleteBehavior.ClientSetNull;
                }
            }

            foreach (var constraint in entity.GetCheckConstraints().Where(c => CheckConstraints.ContainsKey(c.Sql)).ToList())
            {
                entity.RemoveCheckConstraint(constraint.ModelName);
                entity.AddCheckConstraint(constraint.ModelName, CheckConstraints[constraint.Sql]);
            }
        }
    }

    /// <summary>
    /// To SQL Server two nulls are duplicates; to PostgreSQL they aren't. EF leaves nulls out of unique indexes by itself,
    /// but not when the index has a filter of its own.
    /// </summary>
    private static string Filter(IMutableIndex index, string filter)
    {
        var translated = filter is "is_active" ? "is_active = 1" : filter;
        var nullable = index.IsUnique ? index.Properties.Where(p => p.IsColumnNullable()).Select(p => p.GetColumnName()) : [];
        return string.Concat([translated, .. nullable.Where(c => !translated.Contains($"{c}] IS NOT NULL", StringComparison.Ordinal) && !translated.Contains($"{c} IS NOT NULL", StringComparison.Ordinal))
            .Select(c => $" AND {c} IS NOT NULL")]);
    }

    private static string DefaultValue(IMutableProperty property, string sql) =>
        NextValue().Match(sql) is { Success: true } sequence ? $"NEXT VALUE FOR {sequence.Groups[1].Value}"
        // An empty Postgres array; lists are stored as JSON arrays here.
        : sql.StartsWith("'{}'", StringComparison.Ordinal) && property.ClrType != typeof(JsonObject) ? "N'[]'"
        : EmptyJson().Match(sql) is { Success: true } json ? $"N'{json.Groups[1].Value}'"
        : throw new InvalidOperationException($"The default of {property.DeclaringType.DisplayName()}.{property.Name} has no SQL Server equivalent: {sql}");

    [GeneratedRegex(@"^nextval\('([a-z_.]+)'\)$")]
    private static partial Regex NextValue();

    [GeneratedRegex(@"^'(\{\}|\[\])'(::jsonb)?$")]
    private static partial Regex EmptyJson();
}
