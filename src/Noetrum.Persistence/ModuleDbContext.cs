using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Noetrum.Persistence.Auditing;
using Noetrum.Persistence.Outbox;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Persistence;

/// <summary>
/// Base for every module's DbContext: one database schema per module, plus the shared audit and
/// outbox tables so audit entries and events are written in the same transaction as the change.
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options) : DbContext(options)
{
    private static readonly JsonSerializerOptions EventJson = new(JsonSerializerDefaults.Web);

    private readonly ConditionalWeakTable<object, Dictionary<string, string>> _ruleAttributions = [];

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected abstract string Schema { get; }

    /// <summary>Only the Audit module's context returns <c>true</c>, so only it migrates the audit table.</summary>
    protected virtual bool OwnsAuditTable => false;

    /// <summary>Only <see cref="OutboxDbContext"/> returns <c>true</c>, so only it migrates the outbox table.</summary>
    protected virtual bool OwnsOutboxTable => false;

    /// <summary>Queues an event; it is stored by the next <c>SaveChanges</c>, atomically with the other changes.</summary>
    public void EnqueueEvent(string type, object payload, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(payload);
        OutboxMessages.Add(new OutboxMessage(OrderedIds.Next(occurredAt), type, JsonSerializer.Serialize(payload, payload.GetType(), EventJson), occurredAt));
    }

    /// <summary>
    /// Records that a business rule set <paramref name="path"/> (e.g. <c>priority</c> or <c>ext.severity</c>)
    /// on <paramref name="entity"/>. The next <c>SaveChanges</c> tags the matching audit changes with the rule.
    /// </summary>
    public void AttributeToRule(object entity, string path, string ruleKey)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentException.ThrowIfNullOrEmpty(ruleKey);
        _ruleAttributions.GetOrCreateValue(entity)[path] = ruleKey;
    }

    /// <summary>Returns and forgets the rule attributions for <paramref name="entity"/>.</summary>
    internal IReadOnlyDictionary<string, string>? TakeRuleAttributions(object entity) =>
        _ruleAttributions.TryGetValue(entity, out var attributions) && _ruleAttributions.Remove(entity) ? attributions : null;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        base.ConfigureConventions(configurationBuilder);
        if (Database.IsSqlServer())
        {
            SqlServerModel.Configure(configurationBuilder);
        }
        else if (Database.IsNpgsql())
        {
            configurationBuilder.Conventions.Add(_ => new PostgresRowVersionConvention());
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        AuditEntryMapping.Configure(modelBuilder, OwnsAuditTable);
        OutboxMessageMapping.Configure(modelBuilder, OwnsOutboxTable);
        base.OnModelCreating(modelBuilder);
    }
}
