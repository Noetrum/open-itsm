using Microsoft.EntityFrameworkCore;
using Noetrum.Persistence.Auditing;

namespace Noetrum.Persistence;

/// <summary>
/// Base for every module's DbContext: one Postgres schema per module, plus the shared audit table
/// so audit entries are written in the same transaction as the audited change.
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected abstract string Schema { get; }

    /// <summary>Only the Audit module's context returns <c>true</c>, so only it migrates the audit table.</summary>
    protected virtual bool OwnsAuditTable => false;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        AuditEntryMapping.Configure(modelBuilder, OwnsAuditTable);
        base.OnModelCreating(modelBuilder);
    }
}
