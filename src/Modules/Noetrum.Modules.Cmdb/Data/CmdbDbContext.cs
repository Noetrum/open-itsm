using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Persistence;
using Noetrum.Persistence.BulkRuns;
using NpgsqlTypes;

namespace Noetrum.Modules.Cmdb.Data;

public sealed class CmdbDbContext(DbContextOptions<CmdbDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "cmdb";
    public const string SearchVector = TextSearch.Column;

    public DbSet<ConfigurationItem> Items => Set<ConfigurationItem>();

    public DbSet<ItemSource> ItemSources => Set<ItemSource>();

    public DbSet<SourcePrecedence> SourcePrecedence => Set<SourcePrecedence>();

    public DbSet<CiRelationship> Relationships => Set<CiRelationship>();

    public DbSet<WorkItemLink> WorkItemLinks => Set<WorkItemLink>();

    public DbSet<ExpiryReminder> ExpiryReminders => Set<ExpiryReminder>();

    public DbSet<IdentificationRuleSet> IdentificationRules => Set<IdentificationRuleSet>();

    public DbSet<CiCommand> Commands => Set<CiCommand>();

    public DbSet<SoftwareTitle> SoftwareTitles => Set<SoftwareTitle>();

    public DbSet<InstalledSoftware> InstalledSoftware => Set<InstalledSoftware>();

    public DbSet<SoftwareInventory> SoftwareInventories => Set<SoftwareInventory>();

    public DbSet<SoftwareLicence> Licences => Set<SoftwareLicence>();

    public DbSet<LicensedProduct> LicensedProducts => Set<LicensedProduct>();

    public DbSet<Supplier> Suppliers => Set<Supplier>();

    public DbSet<Agreement> Agreements => Set<Agreement>();

    public DbSet<AgreementItem> AgreementItems => Set<AgreementItem>();

    protected override string Schema => SchemaName;

    private static void ConfigureLicences(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SoftwareLicence>(l =>
        {
            l.ToTable("licences");
            l.HasKey(x => x.Id);
            l.Property(x => x.Id).ValueGeneratedNever();
            l.Property(x => x.Name).HasMaxLength(SoftwareLicence.NameMaxLength);
            l.Property(x => x.Notes).HasMaxLength(SoftwareLicence.NotesMaxLength);
            l.Property(x => x.Purchases)
                .HasConversion(v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web), v => JsonSerializer.Deserialize<List<LicencePurchase>>(v, JsonSerializerOptions.Web) ?? new List<LicencePurchase>(),
                    new ValueComparer<List<LicencePurchase>>((a, b) => a != null && b != null && a.SequenceEqual(b), v => v.Aggregate(0, (hash, p) => HashCode.Combine(hash, p)), v => v.ToList()))
                .HasColumnType("jsonb");
            l.Property(x => x.Version).IsRowVersion();
        });

        modelBuilder.Entity<LicensedProduct>(p =>
        {
            p.ToTable("licensed_products");
            p.HasKey(x => x.Id);
            p.Property(x => x.Id).ValueGeneratedNever();
            p.HasIndex(x => x.TitleId).IsUnique();
            p.HasIndex(x => x.LicenceId);
            p.HasOne<SoftwareLicence>().WithMany().HasForeignKey(x => x.LicenceId).OnDelete(DeleteBehavior.Cascade);
            p.HasOne<SoftwareTitle>().WithMany().HasForeignKey(x => x.TitleId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureAgreements(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Supplier>(s =>
        {
            s.ToTable("suppliers");
            s.HasKey(x => x.Id);
            s.Property(x => x.Id).ValueGeneratedNever();
            s.Property(x => x.Name).HasMaxLength(Supplier.NameMaxLength);
            s.Property(x => x.Contact).HasMaxLength(Supplier.ContactMaxLength);
            s.Property(x => x.Notes).HasMaxLength(Supplier.NotesMaxLength);
            s.Property(x => x.Version).IsRowVersion();
            s.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<Agreement>(a =>
        {
            a.ToTable("agreements");
            a.HasKey(x => x.Id);
            a.Property(x => x.Id).ValueGeneratedNever();
            a.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            a.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            a.Property(x => x.AmountPer).HasConversion<string>().HasMaxLength(16);
            a.Property(x => x.Name).HasMaxLength(Agreement.NameMaxLength);
            a.Property(x => x.Reference).HasMaxLength(Agreement.ReferenceMaxLength);
            a.Property(x => x.Notes).HasMaxLength(Agreement.NotesMaxLength);
            a.Property(x => x.Amount).HasPrecision(18, 2);
            a.Property(x => x.Currency).HasMaxLength(3);
            a.Property(x => x.Version).IsRowVersion();
            a.HasIndex(x => x.SupplierId);
            a.HasIndex(x => new { x.Status, x.EndsOn });
            a.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AgreementItem>(l =>
        {
            l.ToTable("agreement_items");
            l.HasKey(x => x.Id);
            l.Property(x => x.Id).ValueGeneratedNever();
            l.HasIndex(x => new { x.AgreementId, x.ItemId }).IsUnique();
            l.HasIndex(x => x.ItemId);
            l.HasOne<Agreement>().WithMany().HasForeignKey(x => x.AgreementId).OnDelete(DeleteBehavior.Cascade);
            l.HasOne<ConfigurationItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasJsonbFunctions(Database.IsSqlServer());
        modelBuilder.AddBulkRuns();


        modelBuilder.Entity<ConfigurationItem>(i =>
        {
            i.ToTable("configuration_items");
            i.HasKey(x => x.Id);
            i.Property(x => x.Id).ValueGeneratedNever();
            i.Property(x => x.TypeKey).HasMaxLength(63);
            i.Property(x => x.CoreTypeKey).HasMaxLength(63);
            i.Property(x => x.Name).HasMaxLength(ConfigurationItem.NameMaxLength);
            i.Property(x => x.Description).HasMaxLength(ConfigurationItem.DescriptionMaxLength);
            i.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            i.Property(x => x.StatusBeforeMissing).HasConversion<string>().HasMaxLength(16);
            i.Property(x => x.Ext).HasJsonbConversion();
            i.Property(x => x.FieldSources).HasJsonbConversion().HasDefaultValueSql("'{}'");
            i.HasMany(x => x.Sources).WithOne().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
            i.Property(x => x.Version).IsRowVersion();
            i.HasIndex(x => new { x.TypeKey, x.Status });
            i.HasIndex(x => x.Name);
            i.Property(x => x.ExternalSource).HasMaxLength(ConfigurationItem.ExternalSourceMaxLength);
            i.Property(x => x.ExternalId).HasMaxLength(ConfigurationItem.ExternalIdMaxLength);

            // One item per external id per integration; concurrent upserts of the same id fail here instead of duplicating.
            i.HasIndex(x => new { x.ExternalSource, x.ExternalId }).IsUnique().HasFilter("external_source IS NOT NULL");
            i.HasIndex(x => x.LastSeenAt).HasFilter("last_seen_at IS NOT NULL");
        });

        modelBuilder.Entity<ItemSource>(s =>
        {
            s.ToTable("item_sources");
            s.HasKey(x => x.Id);
            s.Property(x => x.Id).ValueGeneratedNever();
            s.Property(x => x.Source).HasMaxLength(ConfigurationItem.ExternalSourceMaxLength);
            s.Property(x => x.ExternalId).HasMaxLength(ConfigurationItem.ExternalIdMaxLength);
            s.Property(x => x.MissingStatus).HasConversion<string>().HasMaxLength(16);

            // One item per external id per integration, and one id per integration on an item.
            s.HasIndex(x => new { x.Source, x.ExternalId }).IsUnique();
            s.HasIndex(x => new { x.Source, x.ItemId }).IsUnique();
            s.HasIndex(x => x.ItemId);
        });

        modelBuilder.Entity<SourcePrecedence>(p =>
        {
            p.ToTable("source_precedence");
            p.HasKey(x => x.Id);
            p.Property(x => x.Id).ValueGeneratedNever();
            p.Property(x => x.TypeKey).HasMaxLength(63);
            p.Property(x => x.Version).IsRowVersion();
            p.HasIndex(x => x.TypeKey).IsUnique();
        });

        modelBuilder.Entity<CiRelationship>(r =>
        {
            r.ToTable("relationships");
            r.HasKey(x => x.Id);
            r.Property(x => x.Id).ValueGeneratedNever();
            r.Property(x => x.Kind).HasConversion<string>().HasMaxLength(32);
            r.HasIndex(x => new { x.SourceId, x.Kind, x.TargetId }).IsUnique();
            r.HasIndex(x => x.TargetId);

            // Items are retired, never deleted, so relationships outlive nothing.
            r.HasOne<ConfigurationItem>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<ConfigurationItem>().WithMany().HasForeignKey(x => x.TargetId).OnDelete(DeleteBehavior.Restrict);
            r.ToTable(t => t.HasCheckConstraint("ck_relationships_not_self", "source_id <> target_id"));
        });

        modelBuilder.Entity<WorkItemLink>(l =>
        {
            l.ToTable("work_item_links");
            l.HasKey(x => x.Id);
            l.Property(x => x.Id).ValueGeneratedNever();
            l.HasIndex(x => new { x.WorkItemId, x.ItemId }).IsUnique();
            l.HasIndex(x => x.ItemId);
            l.HasOne<ConfigurationItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ExpiryReminder>(r =>
        {
            r.ToTable("expiry_reminders");
            r.HasKey(x => new { x.ItemId, x.Field });
            r.Property(x => x.Field).HasMaxLength(63);
            r.Property(x => x.Stage).HasConversion<string>().HasMaxLength(16);
            r.HasOne<ConfigurationItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CiCommand>(c =>
        {
            c.ToTable("commands");
            c.HasKey(x => x.Id);
            c.Property(x => x.Id).ValueGeneratedNever();
            c.Property(x => x.Key).HasMaxLength(CiCommand.KeyMaxLength);
            c.Property(x => x.TypeKey).HasMaxLength(63);
            c.Property(x => x.Name).HasMaxLength(CiCommand.NameMaxLength);
            c.Property(x => x.Patch).HasJsonbConversion();
            c.PrimitiveCollection(x => x.Roles).HasDefaultValueSql("'{}'");
            c.Property(x => x.Version).IsRowVersion();
            c.HasIndex(x => x.Key).IsUnique();
            c.HasIndex(x => new { x.TypeKey, x.Order });
        });

        modelBuilder.Entity<IdentificationRuleSet>(r =>
        {
            r.ToTable("identification_rules");
            r.HasKey(x => x.Id);
            r.Property(x => x.Id).ValueGeneratedNever();
            r.Property(x => x.TypeKey).HasMaxLength(63);
            r.Property(x => x.Version).IsRowVersion();
            r.HasIndex(x => x.TypeKey).IsUnique();
        });

        modelBuilder.Entity<SoftwareTitle>(t =>
        {
            t.ToTable("software_titles");
            t.HasKey(x => x.Id);
            t.Property(x => x.Id).ValueGeneratedNever();
            t.Property(x => x.Name).HasMaxLength(SoftwareTitle.NameMaxLength);
            t.Property(x => x.Publisher).HasMaxLength(SoftwareTitle.PublisherMaxLength);
            t.Property(x => x.SortName).HasComputedColumnSql("lower(name)", stored: true);
            t.HasIndex(x => new { x.Name, x.Publisher }).IsUnique();
            t.HasIndex(x => new { x.SortName, x.Id });
        });

        modelBuilder.Entity<InstalledSoftware>(s =>
        {
            s.ToTable("installed_software");
            s.HasKey(x => new { x.ItemId, x.TitleId, x.Version });
            s.Property(x => x.Version).HasMaxLength(Domain.InstalledSoftware.VersionMaxLength);
            s.HasIndex(x => new { x.TitleId, x.Version });
            s.HasOne<ConfigurationItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
            s.HasOne<SoftwareTitle>().WithMany().HasForeignKey(x => x.TitleId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SoftwareInventory>(i =>
        {
            i.ToTable("software_inventories");
            i.HasKey(x => x.ItemId);
            i.Property(x => x.ItemId).ValueGeneratedNever();
            i.Property(x => x.Source).HasMaxLength(ConfigurationItem.ExternalSourceMaxLength);
            i.HasOne<ConfigurationItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        });

        ConfigureLicences(modelBuilder);
        ConfigureAgreements(modelBuilder);

        // Search vectors exist only in Postgres; unit tests use the in-memory provider.
        if (Database.IsNpgsql())
        {
            modelBuilder.Entity<ConfigurationItem>(i =>
            {
                i.Property<NpgsqlTsVector>(SearchVector).HasComputedColumnSql(
                    "setweight(to_tsvector('simple', name), 'A') || setweight(to_tsvector('simple', coalesce(description, '')), 'B')", stored: true);
                i.HasIndex(SearchVector).HasMethod("GIN");

                // Identification rules find items by extension field values with containment (ext @> '{"serial":"X"}').
                i.HasIndex(x => x.Ext).HasMethod("GIN").HasOperators("jsonb_path_ops");
            });
        }
        else if (Database.IsSqlServer())
        {
            modelBuilder.HasSqlServerSearchText<ConfigurationItem>("concat(name, N' ', description)");
        }
    }
}

internal sealed class CmdbDbContextDesignTimeFactory : IDesignTimeDbContextFactory<CmdbDbContext>
{
    public CmdbDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<CmdbDbContext>(CmdbDbContext.SchemaName));
}
