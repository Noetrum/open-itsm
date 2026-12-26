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

    public DbSet<ScheduleState> ScheduleStates => Set<ScheduleState>();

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
            rule.Property(r => r.ScheduleFilter!).HasJsonbConversion();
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

            // Scheduled runs look up what a rule last did to each item.
            run.HasIndex(r => new { r.RuleId, r.WorkItemId });
            run.Property(r => r.RootRule).HasMaxLength(63);
            run.HasIndex(r => new { r.RootRule, r.WorkItemId });
        });

        modelBuilder.Entity<ScheduleState>(state =>
        {
            state.ToTable("schedule_states");
            state.HasKey(s => s.RuleId);
            state.HasOne<AutomationRule>().WithMany().HasForeignKey(s => s.RuleId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

internal sealed class AutomationDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AutomationDbContext>
{
    public AutomationDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<AutomationDbContext>(AutomationDbContext.SchemaName));
}
