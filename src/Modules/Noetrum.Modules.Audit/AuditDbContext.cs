using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Persistence;

namespace Noetrum.Modules.Audit;

/// <summary>Owns the <c>audit.entries</c> table. Other modules write to it through their own contexts.</summary>
public sealed class AuditDbContext(DbContextOptions<AuditDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "audit";

    protected override string Schema => SchemaName;

    protected override bool OwnsAuditTable => true;
}

internal sealed class AuditDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AuditDbContext>
{
    public AuditDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<AuditDbContext>(AuditDbContext.SchemaName));
}
