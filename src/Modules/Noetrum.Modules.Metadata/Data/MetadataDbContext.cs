using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.Metadata.Data;

public sealed class MetadataDbContext(DbContextOptions<MetadataDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "metadata";

    public DbSet<TypeDefinition> Types => Set<TypeDefinition>();

    public DbSet<FieldDefinition> Fields => Set<FieldDefinition>();

    public DbSet<RuleDefinition> Rules => Set<RuleDefinition>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<TypeDefinition>(type =>
        {
            type.ToTable("types");
            type.HasKey(t => t.Id);
            type.Property(t => t.Id).ValueGeneratedNever();
            type.Property(t => t.Key).HasMaxLength(63);
            type.Property(t => t.Name).HasMaxLength(100);
            type.Property(t => t.Description).HasMaxLength(1000);
            type.Property(t => t.ParentKey).HasMaxLength(63);
            type.Property(t => t.Family).HasConversion<string>().HasMaxLength(32);
            type.HasIndex(t => t.Key).IsUnique();
            type.HasIndex(t => t.ParentKey);
        });

        modelBuilder.Entity<FieldDefinition>(field =>
        {
            field.ToTable("fields");
            field.HasKey(f => f.Id);
            field.Property(f => f.Id).ValueGeneratedNever();
            field.Property(f => f.TypeKey).HasMaxLength(63);
            field.Property(f => f.Key).HasMaxLength(63);
            field.Property(f => f.Label).HasMaxLength(100);
            field.Property(f => f.Description).HasMaxLength(1000);
            field.Property(f => f.FieldType).HasConversion<string>().HasMaxLength(32);
            field.Property(f => f.RequiredWhen!).HasJsonbConversion();
            field.Property(f => f.ReferenceTypeKey).HasMaxLength(63);
            field.HasIndex(f => new { f.TypeKey, f.Key }).IsUnique();
        });

        modelBuilder.Entity<RuleDefinition>(rule =>
        {
            rule.ToTable("rules");
            rule.HasKey(r => r.Id);
            rule.Property(r => r.Id).ValueGeneratedNever();
            rule.Property(r => r.TypeKey).HasMaxLength(63);
            rule.Property(r => r.RuleKey).HasMaxLength(63);
            rule.Property(r => r.Kind).HasConversion<string>().HasMaxLength(32);
            // The jsonb converters are declared on the non-nullable node types; EF stores a null property as SQL NULL.
            rule.Property(r => r.Condition!).HasJsonbConversion();
            rule.Property(r => r.Message).HasMaxLength(500);
            rule.Property(r => r.FieldKey).HasMaxLength(63);
            rule.Property(r => r.Value!).HasJsonbConversion();
            rule.Property(r => r.Assignments!).HasJsonbConversion();
            // Rules existing before allowed options were introduced get an empty list.
            rule.Property(r => r.AllowedOptions).HasDefaultValueSql("'{}'::text[]");
            rule.Property(r => r.Version).IsRowVersion();
            rule.HasIndex(r => new { r.TypeKey, r.RuleKey }).IsUnique();
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class MetadataDbContextDesignTimeFactory : IDesignTimeDbContextFactory<MetadataDbContext>
{
    public MetadataDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<MetadataDbContext>(MetadataDbContext.SchemaName));
}
