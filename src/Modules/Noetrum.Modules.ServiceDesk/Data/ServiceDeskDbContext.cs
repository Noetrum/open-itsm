using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;
using NpgsqlTypes;

namespace Noetrum.Modules.ServiceDesk.Data;

public sealed class ServiceDeskDbContext(DbContextOptions<ServiceDeskDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "servicedesk";
    public const string NumberSequence = "work_item_number_seq";

    /// <summary>Shadow property holding the full-text search vector on work items and notes.</summary>
    public const string SearchVector = "SearchVector";

    public DbSet<WorkItem> WorkItems => Set<WorkItem>();

    public DbSet<ExternalRef> ExternalRefs => Set<ExternalRef>();

    public DbSet<WorkItemRelation> Relations => Set<WorkItemRelation>();

    public DbSet<Note> Notes => Set<Note>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasSequence<long>(NumberSequence);

        modelBuilder.Entity<WorkItem>(item =>
        {
            item.ToTable("work_items");
            item.HasKey(w => w.Id);
            item.Property(w => w.Id).ValueGeneratedNever();
            item.Property(w => w.Number).HasDefaultValueSql($"nextval('{SchemaName}.{NumberSequence}')");
            item.Property(w => w.TypeKey).HasMaxLength(63);
            item.Property(w => w.CoreTypeKey).HasMaxLength(63);
            item.Property(w => w.Title).HasMaxLength(WorkItem.TitleMaxLength);
            item.Property(w => w.Description).HasMaxLength(WorkItem.DescriptionMaxLength);
            item.Property(w => w.Status).HasMaxLength(63);
            item.Property(w => w.StateCategory).HasConversion<string>().HasMaxLength(32);
            item.Property(w => w.Ext).HasJsonbConversion();
            item.Property(w => w.Version).IsRowVersion();

            item.HasIndex(w => w.Number).IsUnique();
            item.HasIndex(w => w.TypeKey);
            item.HasIndex(w => w.Status);
            item.HasIndex(w => w.RequesterId);
            item.Property(w => w.Category).HasMaxLength(63);
            item.Property(w => w.Subcategory).HasMaxLength(63);
            item.Property(w => w.Channel).HasMaxLength(63);
            item.Property(w => w.ResolutionCode).HasMaxLength(63);
            item.Property(w => w.ResolutionNotes).HasMaxLength(CoreTypeFields.ResolutionNotesMaxLength);
            item.Property(w => w.RootCause).HasMaxLength(CoreTypeFields.PlanMaxLength);
            item.Property(w => w.Workaround).HasMaxLength(CoreTypeFields.PlanMaxLength);
            item.Property(w => w.ChangeType).HasMaxLength(63);
            item.Property(w => w.ImplementationPlan).HasMaxLength(CoreTypeFields.PlanMaxLength);
            item.Property(w => w.BackoutPlan).HasMaxLength(CoreTypeFields.PlanMaxLength);
            item.Property(w => w.TestPlan).HasMaxLength(CoreTypeFields.PlanMaxLength);

            // Requested-for people see their requests like requesters do, so the access filter needs this index.
            item.HasIndex(w => w.RequestedForId);
            item.HasIndex(w => w.Category);
            item.HasIndex(w => w.CreatedById);
            item.HasIndex(w => w.AssigneeId);
            item.HasIndex(w => w.AssignmentGroupId);
        });

        modelBuilder.Entity<WorkItemRelation>(relation =>
        {
            relation.ToTable("work_item_relations");
            relation.HasKey(r => r.Id);
            relation.Property(r => r.Id).ValueGeneratedNever();
            relation.Property(r => r.Kind).HasConversion<string>().HasMaxLength(32);
            relation.HasIndex(r => new { r.SourceId, r.Kind, r.TargetId }).IsUnique();
            relation.HasIndex(r => r.TargetId);
            relation.HasOne<WorkItem>().WithMany().HasForeignKey(r => r.SourceId).OnDelete(DeleteBehavior.Cascade);
            relation.HasOne<WorkItem>().WithMany().HasForeignKey(r => r.TargetId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExternalRef>(reference =>
        {
            reference.ToTable("external_refs");
            reference.HasKey(r => r.Id);
            reference.Property(r => r.Id).ValueGeneratedNever();
            reference.Property(r => r.Source).HasMaxLength(ExternalRef.SourceMaxLength);
            reference.Property(r => r.ExternalId).HasMaxLength(ExternalRef.ExternalIdMaxLength);

            // One item per id in each source, and one id per source on each item.
            reference.HasIndex(r => new { r.Source, r.ExternalId }).IsUnique();
            reference.HasIndex(r => new { r.WorkItemId, r.Source }).IsUnique();
            reference.HasOne<WorkItem>().WithMany().HasForeignKey(r => r.WorkItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Note>(note =>
        {
            note.ToTable("notes");
            note.HasKey(n => n.Id);
            note.Property(n => n.Id).ValueGeneratedNever();
            note.Property(n => n.Body).HasMaxLength(Note.BodyMaxLength);
            note.Property(n => n.Visibility).HasConversion<string>().HasMaxLength(32);
            note.Property(n => n.AuthorRule).HasMaxLength(Note.RuleKeyMaxLength);

            // Ids are UUIDv7, so (work item, id) serves the journal newest first.
            note.HasIndex(n => new { n.WorkItemId, n.Id });
            note.HasOne<WorkItem>().WithMany().HasForeignKey(n => n.WorkItemId).OnDelete(DeleteBehavior.Cascade);
        });

        // Search text lives in stored generated columns so the domain model stays free of it. Only Postgres
        // has them; unit tests on the in-memory provider skip search (EF caches a model per provider).
        if (Database.IsNpgsql())
        {
            modelBuilder.Entity<WorkItem>(item =>
            {
                item.Property<NpgsqlTsVector>(SearchVector)
                    .HasComputedColumnSql("to_tsvector('simple', title || ' ' || coalesce(description, ''))", stored: true);
                item.HasIndex(SearchVector).HasMethod("GIN");
            });
            modelBuilder.Entity<Note>(note =>
            {
                note.Property<NpgsqlTsVector>(SearchVector).HasComputedColumnSql("to_tsvector('simple', body)", stored: true);
                note.HasIndex(SearchVector).HasMethod("GIN");
            });
        }
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class ServiceDeskDbContextDesignTimeFactory : IDesignTimeDbContextFactory<ServiceDeskDbContext>
{
    public ServiceDeskDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<ServiceDeskDbContext>(ServiceDeskDbContext.SchemaName));
}
