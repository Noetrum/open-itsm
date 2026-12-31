using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

namespace Noetrum.Persistence;

/// <summary>
/// Reads row versions from the <c>xmin</c> system column. The provider only does so by itself for 32-bit properties;
/// ours are 64-bit, because SQL Server's row versions are.
/// </summary>
internal sealed class PostgresRowVersionConvention : IModelFinalizingConvention
{
    public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
    {
        foreach (var property in RowVersions.In(modelBuilder.Metadata))
        {
            property.SetProviderClrType(typeof(uint));
            property.SetColumnType("xid");
            property.SetColumnName("xmin");
        }
    }
}

internal static class RowVersions
{
    /// <summary>The properties mapped with <c>IsRowVersion()</c>.</summary>
    public static IEnumerable<IMutableProperty> In(IConventionModel model) =>
        ((IMutableModel)model).GetEntityTypes()
            .SelectMany(e => e.GetDeclaredProperties())
            .Where(p => p.ClrType == typeof(ulong) && p is { IsConcurrencyToken: true, ValueGenerated: ValueGenerated.OnAddOrUpdate })
            .ToList();
}
