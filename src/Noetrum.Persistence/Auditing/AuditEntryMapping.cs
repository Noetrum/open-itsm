using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Noetrum.Persistence.Auditing;

internal static class AuditEntryMapping
{
    public const string Schema = "audit";
    public const string Table = "entries";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Configure(ModelBuilder modelBuilder, bool ownsTable)
    {
        modelBuilder.Entity<AuditEntry>(entity =>
        {
            // Every module context maps the shared audit table so entries commit with the change;
            // only the Audit module's context creates it in migrations.
            entity.ToTable(Table, Schema, table =>
            {
                if (!ownsTable)
                {
                    table.ExcludeFromMigrations();
                }
            });

            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.ActorId).HasMaxLength(200);
            entity.Property(e => e.ActorKind).HasConversion<string>().HasMaxLength(16);
            entity.Property(e => e.Action).HasConversion<string>().HasMaxLength(16);
            entity.Property(e => e.EntityType).HasMaxLength(100);
            entity.Property(e => e.EntityId).HasMaxLength(200);
            entity.Property(e => e.TraceId).HasMaxLength(64);
            entity.Property(e => e.Via).HasMaxLength(AuditActor.ViaMaxLength);
            entity.Property(e => e.ViaReference).HasMaxLength(AuditActor.ViaReferenceMaxLength);
            entity.Property(e => e.Changes)
                .HasConversion(
                    changes => JsonSerializer.Serialize(changes, Json),
                    json => JsonSerializer.Deserialize<List<AuditChange>>(json, Json) ?? new List<AuditChange>(),
                    new ValueComparer<IReadOnlyList<AuditChange>>(
                        (a, b) => ReferenceEquals(a, b),
                        c => c.Count,
                        c => c))
                .HasColumnType("jsonb");

            entity.HasIndex(e => new { e.EntityType, e.EntityId, e.OccurredAt });
            entity.HasIndex(e => e.OccurredAt);
            entity.HasIndex(e => e.ActorId);
        });
    }
}
