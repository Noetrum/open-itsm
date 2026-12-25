using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.ServiceDesk.Data;

public sealed class ServiceDeskDbContext(DbContextOptions<ServiceDeskDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "servicedesk";
    public const string NumberSequence = "work_item_number_seq";

    public DbSet<WorkItem> WorkItems => Set<WorkItem>();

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
            item.Property(w => w.RequesterSubject).HasMaxLength(WorkItem.SubjectMaxLength);
            item.Property(w => w.CreatedBySubject).HasMaxLength(WorkItem.SubjectMaxLength);
            item.Property(w => w.AssigneeSubject).HasMaxLength(WorkItem.SubjectMaxLength);
            item.Property(w => w.AssignmentGroup).HasMaxLength(WorkItem.SubjectMaxLength);
            item.Property(w => w.Ext).HasJsonbConversion();
            item.Property(w => w.Version).IsRowVersion();

            item.HasIndex(w => w.Number).IsUnique();
            item.HasIndex(w => w.TypeKey);
            item.HasIndex(w => w.Status);
            item.HasIndex(w => w.RequesterSubject);
            item.HasIndex(w => w.CreatedBySubject);
            item.HasIndex(w => w.AssigneeSubject);
            item.HasIndex(w => w.AssignmentGroup);
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class ServiceDeskDbContextDesignTimeFactory : IDesignTimeDbContextFactory<ServiceDeskDbContext>
{
    public ServiceDeskDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<ServiceDeskDbContext>(ServiceDeskDbContext.SchemaName));
}
