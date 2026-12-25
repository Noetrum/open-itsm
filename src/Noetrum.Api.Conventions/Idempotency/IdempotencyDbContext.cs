using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Persistence;

namespace Noetrum.Api.Conventions.Idempotency;

public sealed class IdempotencyDbContext(DbContextOptions<IdempotencyDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "api";

    public DbSet<IdempotencyRecord> Records => Set<IdempotencyRecord>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<IdempotencyRecord>(record =>
        {
            record.ToTable("idempotency_keys");
            record.HasKey(r => r.Id);
            record.Property(r => r.Id).ValueGeneratedNever();
            record.Property(r => r.Scope).HasMaxLength(IdempotencyRecord.ScopeMaxLength);
            record.Property(r => r.Key).HasMaxLength(IdempotencyRecord.KeyMaxLength);
            record.Property(r => r.RequestHash).HasMaxLength(64);
            record.Property(r => r.ContentType).HasMaxLength(200);
            record.Property(r => r.Location).HasMaxLength(2000);
            record.Property(r => r.ETag).HasMaxLength(200);
            record.HasIndex(r => new { r.Scope, r.Key }).IsUnique();
            record.HasIndex(r => r.ExpiresAt);
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class IdempotencyDbContextDesignTimeFactory : IDesignTimeDbContextFactory<IdempotencyDbContext>
{
    public IdempotencyDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<IdempotencyDbContext>(IdempotencyDbContext.SchemaName));
}
