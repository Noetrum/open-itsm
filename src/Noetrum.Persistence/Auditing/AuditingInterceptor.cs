using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Noetrum.SharedKernel.Auditing;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Persistence.Auditing;

/// <summary>
/// Adds an <see cref="AuditEntry"/> for every change to an <see cref="AuditedAttribute"/> entity
/// before the context saves, so the audit rows commit (or roll back) with the change itself.
/// </summary>
internal sealed class AuditingInterceptor(IAuditActorAccessor actorAccessor, TimeProvider timeProvider) : SaveChangesInterceptor
{
    internal static readonly JsonNode Redacted = JsonValue.Create("[redacted]");

    private static readonly JsonSerializerOptions ValueJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        AddAuditEntries(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        AddAuditEntries(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void AddAuditEntries(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        context.ChangeTracker.DetectChanges();

        // Materialize first: adding audit entries while enumerating the tracker would modify it.
        var tracked = context.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        var actor = AuditActorScope.Current ?? actorAccessor.Current;
        var now = timeProvider.GetUtcNow();
        var traceId = Activity.Current?.TraceId.ToString();

        foreach (var entry in tracked)
        {
            if (entry.Entity is AuditEntry)
            {
                if (entry.State != EntityState.Added)
                {
                    throw new InvalidOperationException("Audit entries are append-only and cannot be modified or deleted.");
                }

                continue;
            }

            var audited = entry.Metadata.ClrType.GetCustomAttribute<AuditedAttribute>(inherit: true);
            if (audited is null)
            {
                continue;
            }

            var changes = BuildChanges(entry);
            if (context is ModuleDbContext module && module.TakeRuleAttributions(entry.Entity) is { } attributions)
            {
                changes = AttributeToRules(changes, attributions);
            }

            if (entry.State == EntityState.Modified && changes.Count == 0)
            {
                continue;
            }

            context.Add(new AuditEntry(
                OrderedIds.Next(now),
                now,
                actor.Id,
                actor.Kind,
                ToAction(entry.State),
                audited.EntityType,
                EntityId(entry),
                changes,
                traceId,
                actor.Via,
                actor.ViaReference));
        }
    }

    private static List<AuditChange> BuildChanges(EntityEntry entry)
    {
        var changes = new List<AuditChange>();

        foreach (var property in entry.Properties)
        {
            // Computed columns (such as search vectors) derive from audited fields; recording them is noise.
            if (property.Metadata.IsPrimaryKey() || property.Metadata.GetComputedColumnSql() is not null)
            {
                continue;
            }

            var clrProperty = property.Metadata.PropertyInfo;
            if (clrProperty?.GetCustomAttribute<AuditIgnoreAttribute>() is not null)
            {
                continue;
            }

            if (entry.State == EntityState.Modified && !property.IsModified)
            {
                continue;
            }

            var before = entry.State == EntityState.Added ? null : ToJson(property.OriginalValue);
            var after = entry.State == EntityState.Deleted ? null : ToJson(property.CurrentValue);
            var diff = JsonDiff.Diff(CamelCase(property.Metadata.Name), before, after);

            if (clrProperty?.GetCustomAttribute<AuditRedactAttribute>() is not null)
            {
                diff = [.. diff.Select(c => c with { Old = c.Old is null ? null : Redacted.DeepClone(), New = c.New is null ? null : Redacted.DeepClone() })];
            }

            changes.AddRange(diff);
        }

        return changes;
    }

    /// <summary>Tags each change whose path is, or lies under, a rule-attributed path.</summary>
    private static List<AuditChange> AttributeToRules(List<AuditChange> changes, IReadOnlyDictionary<string, string> attributions) =>
        [.. changes.Select(change =>
        {
            foreach (var (path, ruleKey) in attributions)
            {
                if (change.Path == path || change.Path.StartsWith(path + ".", StringComparison.Ordinal))
                {
                    return change with { RuleKey = ruleKey };
                }
            }

            return change;
        })];

    private static JsonNode? ToJson(object? value) => value switch
    {
        null => null,
        JsonNode node => node.DeepClone(),
        _ => JsonSerializer.SerializeToNode(value, value.GetType(), ValueJson),
    };

    private static string EntityId(EntityEntry entry)
    {
        var key = entry.Metadata.FindPrimaryKey()
            ?? throw new InvalidOperationException($"Audited entity {entry.Metadata.ClrType.Name} has no primary key.");

        var parts = key.Properties.Select(p =>
        {
            var property = entry.Property(p.Name);
            if (property.IsTemporary)
            {
                throw new InvalidOperationException($"Audited entity {entry.Metadata.ClrType.Name} must use client-generated keys.");
            }

            return Convert.ToString(property.CurrentValue, System.Globalization.CultureInfo.InvariantCulture);
        });

        return string.Join("|", parts);
    }

    private static AuditAction ToAction(EntityState state) => state switch
    {
        EntityState.Added => AuditAction.Created,
        EntityState.Deleted => AuditAction.Deleted,
        _ => AuditAction.Updated,
    };

    private static string CamelCase(string name) =>
        name.Length == 0 ? name : string.Concat(char.ToLowerInvariant(name[0]).ToString(), name.AsSpan(1));
}
