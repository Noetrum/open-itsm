using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.EmailIntake.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.EmailIntake.Data;

public sealed class EmailIntakeDbContext(DbContextOptions<EmailIntakeDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "email_intake";

    public DbSet<InboundMessage> Messages => Set<InboundMessage>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<InboundMessage>(m =>
        {
            m.ToTable("messages");
            m.HasKey(x => x.Id);
            m.Property(x => x.Id).ValueGeneratedNever();
            m.Property(x => x.MailboxKey).HasMaxLength(63);
            m.Property(x => x.MessageKey).HasMaxLength(InboundMessage.MessageKeyLength);
            m.Property(x => x.Sender).HasMaxLength(InboundMessage.SenderMaxLength);
            m.Property(x => x.Subject).HasMaxLength(InboundMessage.SubjectMaxLength);
            m.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(32);
            m.Property(x => x.Reason).HasMaxLength(InboundMessage.ReasonMaxLength);

            // Each message is handled once, however often the mailbox hands it over.
            m.HasIndex(x => new { x.MailboxKey, x.MessageKey }).IsUnique();

            // The per-person hourly limit, and pruning.
            m.HasIndex(x => new { x.PersonId, x.ProcessedAt });
            m.HasIndex(x => x.ProcessedAt);
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class EmailIntakeDbContextDesignTimeFactory : IDesignTimeDbContextFactory<EmailIntakeDbContext>
{
    public EmailIntakeDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<EmailIntakeDbContext>(EmailIntakeDbContext.SchemaName));
}
