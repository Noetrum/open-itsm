using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.Sla.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.Sla.Data;

public sealed class SlaDbContext(DbContextOptions<SlaDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "sla";

    public DbSet<SlaCalendar> Calendars => Set<SlaCalendar>();

    public DbSet<SlaPolicy> Policies => Set<SlaPolicy>();

    public DbSet<SlaItem> Items => Set<SlaItem>();

    public DbSet<SlaItemEvent> ItemEvents => Set<SlaItemEvent>();

    public DbSet<SlaTimer> Timers => Set<SlaTimer>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<SlaCalendar>(c =>
        {
            c.ToTable("calendars");
            c.HasKey(x => x.Id);
            c.Property(x => x.Id).ValueGeneratedNever();
            c.Property(x => x.Key).HasMaxLength(63);
            c.Property(x => x.Name).HasMaxLength(100);
            c.Property(x => x.Description).HasMaxLength(1000);
            c.Property(x => x.TimeZone).HasMaxLength(64);
            c.Property(x => x.Hours).HasJsonbConversion();
            c.Property(x => x.Holidays).HasJsonbConversion();
            c.Property(x => x.Version).IsRowVersion();
            c.HasIndex(x => x.Key).IsUnique();
        });

        modelBuilder.Entity<SlaPolicy>(p =>
        {
            p.ToTable("policies");
            p.HasKey(x => x.Id);
            p.Property(x => x.Id).ValueGeneratedNever();
            p.Property(x => x.Key).HasMaxLength(63);
            p.Property(x => x.Name).HasMaxLength(100);
            p.Property(x => x.Description).HasMaxLength(1000);
            p.Property(x => x.TypeKey).HasMaxLength(63);

            // EF maps the nullable column through the non-nullable builder; null stays null.
            p.Property(x => x.Condition!).HasJsonbConversion();
            p.Property(x => x.Version).IsRowVersion();
            p.HasIndex(x => x.Key).IsUnique();

            // A calendar in use can't be deleted.
            p.HasOne<SlaCalendar>().WithMany().HasForeignKey(x => x.CalendarId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SlaItem>(i =>
        {
            i.ToTable("items");
            i.HasKey(x => x.WorkItemId);
            i.Property(x => x.WorkItemId).ValueGeneratedNever();
            i.Property(x => x.TypeKey).HasMaxLength(63);
            i.Property(x => x.InitialCategory).HasConversion<string>().HasMaxLength(16);
            i.Property(x => x.PolicyKey).HasMaxLength(63);
            i.Property(x => x.PolicyName).HasMaxLength(100);
            i.Ignore(x => x.HasSla);
        });

        modelBuilder.Entity<SlaItemEvent>(e =>
        {
            e.ToTable("item_events");
            e.HasKey(x => x.EventId);
            e.Property(x => x.EventId).ValueGeneratedNever();
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => new { x.WorkItemId, x.OccurredAt });
            e.HasIndex(x => x.OccurredAt);
        });

        modelBuilder.Entity<SlaTimer>(t =>
        {
            t.ToTable("timers");
            t.HasKey(x => x.Id);
            t.Property(x => x.Id).ValueGeneratedNever();
            t.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            t.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            t.Ignore(x => x.State);
            t.HasIndex(x => new { x.WorkItemId, x.Kind }).IsUnique();

            // The breach worker's scans: only timers still waiting for their warning or breach are indexed.
            t.HasIndex(x => x.WarnAt).HasFilter("warned_at IS NULL");
            t.HasIndex(x => x.DueAt).HasFilter("breached_at IS NULL");
            t.HasOne<SlaItem>().WithMany().HasForeignKey(x => x.WorkItemId).OnDelete(DeleteBehavior.Cascade);
            t.HasOne<SlaCalendar>().WithMany().HasForeignKey(x => x.CalendarId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class SlaDbContextDesignTimeFactory : IDesignTimeDbContextFactory<SlaDbContext>
{
    public SlaDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<SlaDbContext>(SlaDbContext.SchemaName));
}
