using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.Integrations.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.Integrations.Data;

public sealed class IntegrationsDbContext(DbContextOptions<IntegrationsDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "integrations";

    public DbSet<AllowedOrigin> AllowedOrigins => Set<AllowedOrigin>();

    public DbSet<AllowedNetwork> AllowedNetworks => Set<AllowedNetwork>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<AllowedOrigin>(origin =>
        {
            origin.ToTable("allowed_origins");
            origin.HasKey(o => o.Id);
            origin.Property(o => o.Id).ValueGeneratedNever();
            origin.Property(o => o.Origin).HasMaxLength(AllowedOrigin.OriginMaxLength);
            origin.Property(o => o.Description).HasMaxLength(AllowedOrigin.DescriptionMaxLength);
            origin.HasIndex(o => o.Origin).IsUnique();
        });

        modelBuilder.Entity<AllowedNetwork>(network =>
        {
            network.ToTable("allowed_networks");
            network.HasKey(n => n.Id);
            network.Property(n => n.Id).ValueGeneratedNever();
            network.Property(n => n.ClientId).HasMaxLength(AllowedNetwork.ClientIdMaxLength);
            network.Property(n => n.Network).HasMaxLength(AllowedNetwork.NetworkMaxLength);
            network.Property(n => n.Description).HasMaxLength(AllowedNetwork.DescriptionMaxLength);
            network.HasIndex(n => new { n.ClientId, n.Network }).IsUnique();
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class IntegrationsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<IntegrationsDbContext>
{
    public IntegrationsDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<IntegrationsDbContext>(IntegrationsDbContext.SchemaName));
}
