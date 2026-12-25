using Microsoft.EntityFrameworkCore;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Persistence.Outbox;

internal static class OutboxMessageMapping
{
    public const string Schema = "outbox";
    public const string Table = "messages";

    public static void Configure(ModelBuilder modelBuilder, bool ownsTable)
    {
        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            // Like the audit table: every module context maps it so events commit with the change
            // that produced them; only OutboxDbContext creates it in migrations.
            entity.ToTable(Table, Schema, table =>
            {
                if (!ownsTable)
                {
                    table.ExcludeFromMigrations();
                }
            });

            entity.HasKey(m => m.Id);
            entity.Property(m => m.Id).ValueGeneratedNever();
            entity.Property(m => m.Type).HasMaxLength(100);
            entity.Property(m => m.Payload).HasColumnType("jsonb");
            entity.Property(m => m.LastError).HasMaxLength(2000);
            entity.Ignore(m => m.IsProcessed);

            // The dispatcher's query: pending messages in order.
            entity.HasIndex(m => m.OccurredAt).HasFilter("processed_at IS NULL");
        });
    }
}
