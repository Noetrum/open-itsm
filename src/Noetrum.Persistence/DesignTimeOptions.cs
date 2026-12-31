using Microsoft.EntityFrameworkCore;

namespace Noetrum.Persistence;

/// <summary>
/// Builds options for <c>dotnet ef</c> so migrations can be generated without a running database.
/// Set <c>NOETRUM_DESIGN_CONNECTION</c> to target a real database for <c>dotnet ef database update</c>.
/// </summary>
public static class DesignTimeOptions
{
    public static DbContextOptions<TContext> Create<TContext>(string schema, DatabaseProvider provider = DatabaseProvider.PostgreSql)
        where TContext : DbContext
    {
        var connection = Environment.GetEnvironmentVariable("NOETRUM_DESIGN_CONNECTION")
            ?? (provider == DatabaseProvider.SqlServer
                ? "Server=localhost;Database=noetrum;Integrated Security=true"
                : "Host=localhost;Database=noetrum;Username=noetrum");
        var builder = new DbContextOptionsBuilder<TContext>();
        PersistenceServiceCollectionExtensions.Configure(builder, provider, connection, schema);
        return builder.Options;
    }
}
