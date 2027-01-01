using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.Notifications.Data;

public sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "notifications";

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<EmailMessage> Emails => Set<EmailMessage>();

    public DbSet<NotificationPreference> Preferences => Set<NotificationPreference>();

    public DbSet<Announcement> Announcements => Set<Announcement>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Notification>(n =>
        {
            n.ToTable("notifications");
            n.HasKey(x => x.Id);
            n.Property(x => x.Id).ValueGeneratedNever();
            n.Property(x => x.Kind).HasConversion<string>().HasMaxLength(32);
            n.Property(x => x.WorkItemNumber).HasMaxLength(Notification.NumberMaxLength);
            n.Property(x => x.Summary).HasMaxLength(Notification.SummaryMaxLength);
            n.Property(x => x.ItemTitle).HasMaxLength(Notification.ItemTitleMaxLength);
            n.Property(x => x.Excerpt).HasMaxLength(Notification.ExcerptMaxLength);

            // At least-once delivery: an event notifies each person of each kind once.
            n.HasIndex(x => new { x.SourceEventId, x.RecipientId, x.Kind }).IsUnique();
            n.HasIndex(x => new { x.RecipientId, x.Id });
            n.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<EmailMessage>(e =>
        {
            e.ToTable("emails");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ToAddress).HasMaxLength(EmailMessage.AddressMaxLength);
            e.Property(x => x.Subject).HasMaxLength(EmailMessage.SubjectMaxLength);
            e.Property(x => x.Body).HasMaxLength(EmailMessage.BodyMaxLength);
            e.Property(x => x.LastError).HasMaxLength(EmailMessage.ErrorMaxLength);
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasIndex(x => x.NotificationId).IsUnique();
            e.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<Announcement>(a =>
        {
            a.ToTable("announcements");
            a.HasKey(x => x.Id);
            a.Property(x => x.Id).ValueGeneratedNever();
            a.Property(x => x.Kind).HasConversion<string>().HasMaxLength(32);
            a.Property(x => x.Audience).HasConversion<string>().HasMaxLength(32);
            a.Property(x => x.Title).HasMaxLength(Announcement.TitleMaxLength);
            a.Property(x => x.Body).HasMaxLength(Announcement.BodyMaxLength);
            a.Property(x => x.Version).IsRowVersion();
            a.HasIndex(x => x.ShowFrom);
        });

        modelBuilder.Entity<NotificationPreference>(p =>
        {
            p.ToTable("preferences");
            p.HasKey(x => x.PersonId);
            p.Property(x => x.PersonId).ValueGeneratedNever();
            p.Property(x => x.Language).HasMaxLength(NotificationPreference.LanguageMaxLength);
            p.PrimitiveCollection(x => x.MutedEmailKinds).ElementType(t => t.HasConversion<string>().HasMaxLength(32));
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class NotificationsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<NotificationsDbContext>
{
    public NotificationsDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<NotificationsDbContext>(NotificationsDbContext.SchemaName));
}
