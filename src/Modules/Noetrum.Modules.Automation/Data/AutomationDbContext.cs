using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.Automation.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.Automation.Data;

public sealed class AutomationDbContext(DbContextOptions<AutomationDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "automation";

    public DbSet<AutomationRule> Rules => Set<AutomationRule>();

    public DbSet<AutomationRun> Runs => Set<AutomationRun>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<AutomationRule>(rule =>
        {
            rule.ToTable("rules");
            rule.HasKey(r => r.Id);
            rule.Property(r => r.Id).ValueGeneratedNever();
            rule.Property(r => r.Key).HasMaxLength(63);
            rule.Property(r => r.Name).HasMaxLength(100);
            rule.Property(r => r.Description).HasMaxLength(1000);
            rule.Property(r => r.TypeKey).HasMaxLength(63);
            rule.Property(r => r.Triggers).HasDefaultValueSql("'{}'::text[]");
            rule.Property(r => r.Condition!).HasJsonbConversion();
            rule.Property(r => r.Actions).HasJsonbConversion();
            rule.Property(r => r.Version).IsRowVersion();
            rule.HasIndex(r => r.Key).IsUnique();
        });

        modelBuilder.Entity<AutomationRun>(run =>
        {
            run.ToTable("runs");
            run.HasKey(r => r.Id);
            run.Property(r => r.Id).ValueGeneratedNever();
            run.Property(r => r.RuleKey).HasMaxLength(63);
            run.Property(r => r.EventType).HasMaxLength(100);
            run.Property(r => r.Status).HasConversion<string>().HasMaxLength(16);
            run.Property(r => r.Detail).HasMaxLength(AutomationRun.DetailMaxLength);
            run.HasIndex(r => new { r.MessageId, r.RuleId }).IsUnique();
            run.HasIndex(r => new { r.RuleKey, r.StartedAt });
            run.HasIndex(r => new { r.WorkItemId, r.StartedAt });
        });
    }
}

internal sealed class AutomationDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AutomationDbContext>
{
    public AutomationDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<AutomationDbContext>(AutomationDbContext.SchemaName));
}
