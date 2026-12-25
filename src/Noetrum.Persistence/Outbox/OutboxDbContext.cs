using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Noetrum.Persistence.Outbox;

/// <summary>Owns the shared outbox table and is what the dispatcher reads and updates.</summary>
public sealed class OutboxDbContext(DbContextOptions<OutboxDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = OutboxMessageMapping.Schema;

    protected override string Schema => SchemaName;

    protected override bool OwnsOutboxTable => true;
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class OutboxDbContextDesignTimeFactory : IDesignTimeDbContextFactory<OutboxDbContext>
{
    public OutboxDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<OutboxDbContext>(OutboxDbContext.SchemaName));
}
