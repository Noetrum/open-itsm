using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.Integrations.Application;
using Noetrum.Modules.Integrations.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.Integrations.Data;

public sealed class IntegrationsDbContext(DbContextOptions<IntegrationsDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "integrations";

    public DbSet<AllowedOrigin> AllowedOrigins => Set<AllowedOrigin>();

    public DbSet<AllowedNetwork> AllowedNetworks => Set<AllowedNetwork>();

    public DbSet<IntegrationClient> Clients => Set<IntegrationClient>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    public DbSet<EnrolledAgent> Agents => Set<EnrolledAgent>();

    public DbSet<PublishedEvent> Events => Set<PublishedEvent>();

    public DbSet<WebhookSubscription> Webhooks => Set<WebhookSubscription>();

    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();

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

        modelBuilder.Entity<IntegrationClient>(client =>
        {
            client.ToTable("clients");
            client.HasKey(c => c.Id);
            client.Property(c => c.Id).ValueGeneratedNever();
            client.Property(c => c.ClientId).HasMaxLength(AllowedNetwork.ClientIdMaxLength);
            client.Property(c => c.Name).HasMaxLength(IntegrationClient.NameMaxLength);
            client.Property(c => c.Description).HasMaxLength(IntegrationClient.DescriptionMaxLength);
            client.Property(c => c.Permissions).HasDefaultValueSql("'{}'::text[]");
            client.Property(c => c.Version).IsRowVersion();
            client.HasIndex(c => c.ClientId).IsUnique();
        });

        modelBuilder.Entity<ApiKey>(key =>
        {
            key.ToTable("api_keys");
            key.HasKey(k => k.Id);
            key.Property(k => k.Id).ValueGeneratedNever();
            key.Property(k => k.Name).HasMaxLength(ApiKey.NameMaxLength);
            key.Property(k => k.Prefix).HasMaxLength(ApiKeySecrets.PrefixLength);
            key.Property(k => k.SecretHash).HasMaxLength(32);
            key.Property(k => k.Permissions).HasDefaultValueSql("'{}'::text[]");
            key.HasIndex(k => k.Prefix).IsUnique();
            key.HasIndex(k => k.IntegrationClientId);
            key.HasOne<IntegrationClient>().WithMany().HasForeignKey(k => k.IntegrationClientId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EnrolledAgent>(agent =>
        {
            agent.ToTable("agents");
            agent.HasKey(a => a.Id);
            agent.Property(a => a.Id).ValueGeneratedNever();
            agent.Property(a => a.ExternalId).HasMaxLength(EnrolledAgent.ExternalIdMaxLength);
            agent.Property(a => a.Name).HasMaxLength(EnrolledAgent.NameMaxLength);
            agent.Property(a => a.KeyPrefix).HasMaxLength(ApiKeySecrets.PrefixLength);
            agent.Property(a => a.KeyHash).HasMaxLength(32);
            agent.Property(a => a.NextKeyPrefix).HasMaxLength(ApiKeySecrets.PrefixLength);
            agent.Property(a => a.NextKeyHash).HasMaxLength(32);
            agent.Property(a => a.Version).IsRowVersion();
            agent.HasIndex(a => new { a.IntegrationClientId, a.ExternalId }).IsUnique();
            agent.HasIndex(a => a.KeyPrefix).IsUnique();
            agent.HasIndex(a => a.NextKeyPrefix).IsUnique();
            agent.HasOne<IntegrationClient>().WithMany().HasForeignKey(a => a.IntegrationClientId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PublishedEvent>(evt =>
        {
            evt.ToTable("events");
            evt.HasKey(e => e.Id);
            evt.Property(e => e.Id).ValueGeneratedNever();
            evt.Property(e => e.Sequence).UseIdentityAlwaysColumn();
            evt.Property(e => e.Type).HasMaxLength(100);
            evt.Property(e => e.Subject).HasMaxLength(200);
            evt.Property(e => e.Data).HasColumnType("jsonb");
            evt.HasIndex(e => e.Sequence).IsUnique();
            evt.HasIndex(e => e.RecordedAt);
        });

        modelBuilder.Entity<WebhookSubscription>(hook =>
        {
            hook.ToTable("webhooks");
            hook.HasKey(h => h.Id);
            hook.Property(h => h.Id).ValueGeneratedNever();
            hook.Property(h => h.Name).HasMaxLength(WebhookSubscription.NameMaxLength);
            hook.Property(h => h.Url).HasMaxLength(WebhookSubscription.UrlMaxLength);
            hook.Property(h => h.EventTypes).HasDefaultValueSql("'{}'::text[]");
            hook.Property(h => h.Condition).HasColumnType("jsonb");
            hook.Property(h => h.Secret).HasMaxLength(WebhookSubscription.SecretMaxLength);
            hook.Property(h => h.Version).IsRowVersion();
            hook.HasIndex(h => h.IntegrationClientId);
            hook.HasOne<IntegrationClient>().WithMany().HasForeignKey(h => h.IntegrationClientId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WebhookDelivery>(delivery =>
        {
            delivery.ToTable("webhook_deliveries");
            delivery.HasKey(d => d.Id);
            delivery.Property(d => d.Id).ValueGeneratedNever();
            delivery.Property(d => d.EventType).HasMaxLength(100);
            delivery.Property(d => d.LastError).HasMaxLength(WebhookDelivery.MaxErrorLength);
            delivery.HasIndex(d => new { d.SubscriptionId, d.EventId }).IsUnique();
            delivery.HasIndex(d => new { d.SubscriptionId, d.CreatedAt });
            delivery.HasIndex(d => new { d.Status, d.NextAttemptAt });
            delivery.HasOne<WebhookSubscription>().WithMany().HasForeignKey(d => d.SubscriptionId).OnDelete(DeleteBehavior.Cascade);
            delivery.HasOne<PublishedEvent>().WithMany().HasForeignKey(d => d.EventId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class IntegrationsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<IntegrationsDbContext>
{
    public IntegrationsDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<IntegrationsDbContext>(IntegrationsDbContext.SchemaName));
}
