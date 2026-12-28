using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.Settings.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.Settings.Data;

public sealed class SettingsDbContext(DbContextOptions<SettingsDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "settings";

    public DbSet<SystemSetting> Settings => Set<SystemSetting>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<SystemSetting>(s =>
        {
            s.ToTable("settings");
            s.HasKey(x => x.Key);
            s.Property(x => x.Key).HasMaxLength(100);
            s.Property(x => x.Version).IsRowVersion();
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class SettingsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<SettingsDbContext>
{
    public SettingsDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<SettingsDbContext>(SettingsDbContext.SchemaName));
}
