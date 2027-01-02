using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;
using Noetrum.Persistence.BulkRuns;
using NpgsqlTypes;

namespace Noetrum.Modules.ServiceDesk.Data;

public sealed class ServiceDeskDbContext(DbContextOptions<ServiceDeskDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "servicedesk";
    public const string NumberSequence = "work_item_number_seq";

    /// <summary>Shadow property holding the full-text search vector on work items and notes.</summary>
    public const string SearchVector = TextSearch.Column;

    public DbSet<WorkItem> WorkItems => Set<WorkItem>();

    public DbSet<ExternalRef> ExternalRefs => Set<ExternalRef>();

    public DbSet<AlertEpisode> AlertEpisodes => Set<AlertEpisode>();

    public DbSet<WorkItemRelation> Relations => Set<WorkItemRelation>();

    public DbSet<EscalationDestination> EscalationDestinations => Set<EscalationDestination>();

    public DbSet<Escalation> Escalations => Set<Escalation>();

    public DbSet<Note> Notes => Set<Note>();

    public DbSet<Attachment> Attachments => Set<Attachment>();

    public DbSet<Watcher> Watchers => Set<Watcher>();

    public DbSet<TeamAssignment> TeamAssignments => Set<TeamAssignment>();

    public DbSet<AssignmentPause> AssignmentPauses => Set<AssignmentPause>();

    public DbSet<RecurringTicket> RecurringTickets => Set<RecurringTicket>();

    public DbSet<RecurringTicketState> RecurringTicketStates => Set<RecurringTicketState>();

    public DbSet<SavedReport> SavedReports => Set<SavedReport>();

    public DbSet<Dashboard> Dashboards => Set<Dashboard>();

    public DbSet<HomePage> HomePages => Set<HomePage>();

    public DbSet<Chat> Chats => Set<Chat>();

    public DbSet<ChatTeam> ChatTeams => Set<ChatTeam>();

    public DbSet<ChatAvailability> ChatAvailabilities => Set<ChatAvailability>();

    public DbSet<Release> Releases => Set<Release>();

    public DbSet<ReleaseChange> ReleaseChanges => Set<ReleaseChange>();

    public DbSet<TimeEntry> TimeEntries => Set<TimeEntry>();

    public DbSet<SurveyAnswer> SurveyAnswers => Set<SurveyAnswer>();

    public DbSet<AttachmentContent> AttachmentContents => Set<AttachmentContent>();

    public DbSet<ApprovalPolicy> ApprovalPolicies => Set<ApprovalPolicy>();

    public DbSet<Approval> Approvals => Set<Approval>();

    public DbSet<ApprovalApprover> ApprovalApprovers => Set<ApprovalApprover>();

    public DbSet<ApprovalDecision> ApprovalDecisions => Set<ApprovalDecision>();

    public DbSet<SavedView> SavedViews => Set<SavedView>();

    public DbSet<WorkItemCommand> WorkItemCommands => Set<WorkItemCommand>();

    public DbSet<CatalogItem> CatalogItems => Set<CatalogItem>();

    public DbSet<CatalogRequest> CatalogRequests => Set<CatalogRequest>();

    public DbSet<FulfilmentStep> FulfilmentSteps => Set<FulfilmentStep>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasSequence<long>(NumberSequence);
        modelBuilder.HasJsonbFunctions(Database.IsSqlServer());
        modelBuilder.AddBulkRuns();


        modelBuilder.Entity<WorkItem>(item =>
        {
            item.ToTable("work_items");
            item.HasKey(w => w.Id);
            item.Property(w => w.Id).ValueGeneratedNever();
            item.Property(w => w.Number).HasDefaultValueSql($"nextval('{SchemaName}.{NumberSequence}')");
            item.Property(w => w.TypeKey).HasMaxLength(63);
            item.Property(w => w.CoreTypeKey).HasMaxLength(63);
            item.Property(w => w.Title).HasMaxLength(WorkItem.TitleMaxLength);
            item.Property(w => w.Description).HasMaxLength(WorkItem.DescriptionMaxLength);
            item.Property(w => w.Status).HasMaxLength(63);
            item.Property(w => w.StateCategory).HasConversion<string>().HasMaxLength(32);
            item.Property(w => w.Ext).HasJsonbConversion();
            item.Property(w => w.Version).IsRowVersion();

            item.HasIndex(w => w.Number).IsUnique();
            item.HasIndex(w => w.TypeKey);
            item.HasIndex(w => w.Status);
            item.HasIndex(w => w.RequesterId);
            item.Property(w => w.Category).HasMaxLength(63);
            item.Property(w => w.Subcategory).HasMaxLength(63);
            item.Property(w => w.Channel).HasMaxLength(63);
            item.Property(w => w.ResolutionCode).HasMaxLength(63);
            item.Property(w => w.ResolutionNotes).HasMaxLength(CoreTypeFields.ResolutionNotesMaxLength);
            item.Property(w => w.RootCause).HasMaxLength(CoreTypeFields.PlanMaxLength);
            item.Property(w => w.Workaround).HasMaxLength(CoreTypeFields.PlanMaxLength);
            item.Property(w => w.ChangeType).HasMaxLength(63);
            item.Property(w => w.ImplementationPlan).HasMaxLength(CoreTypeFields.PlanMaxLength);
            item.Property(w => w.BackoutPlan).HasMaxLength(CoreTypeFields.PlanMaxLength);
            item.Property(w => w.TestPlan).HasMaxLength(CoreTypeFields.PlanMaxLength);
            item.Property(w => w.BusinessJustification).HasMaxLength(CoreTypeFields.ResolutionNotesMaxLength);

            // Requested-for people see their requests like requesters do, so the access filter needs this index.
            item.HasIndex(w => w.RequestedForId);
            item.HasIndex(w => w.Category);
            item.HasIndex(w => w.CreatedById);
            item.HasIndex(w => w.AssigneeId);
            item.HasIndex(w => w.AssignmentGroupId);

            // Automatic assignment asks when each member of a team last got one of its items.
            item.HasIndex(w => new { w.AssignmentGroupId, w.AssigneeId, w.AssignedAt });

            // Dashboards count open items by state and type, and items created or resolved in a window.
            item.HasIndex(w => new { w.StateCategory, w.CoreTypeKey });
            item.HasIndex(w => w.CreatedAt);
            item.HasIndex(w => w.ResolvedAt).HasFilter("resolved_at IS NOT NULL");
        });

        modelBuilder.Entity<WorkItemRelation>(relation =>
        {
            relation.ToTable("work_item_relations");
            relation.HasKey(r => r.Id);
            relation.Property(r => r.Id).ValueGeneratedNever();
            relation.Property(r => r.Kind).HasConversion<string>().HasMaxLength(32);
            relation.HasIndex(r => new { r.SourceId, r.Kind, r.TargetId }).IsUnique();
            relation.HasIndex(r => r.TargetId);
            relation.HasOne<WorkItem>().WithMany().HasForeignKey(r => r.SourceId).OnDelete(DeleteBehavior.Cascade);
            relation.HasOne<WorkItem>().WithMany().HasForeignKey(r => r.TargetId).OnDelete(DeleteBehavior.Cascade);
        });

        ConfigureApprovals(modelBuilder);
        ConfigureCatalog(modelBuilder);
        ConfigureEscalations(modelBuilder);

        modelBuilder.Entity<AlertEpisode>(episode =>
        {
            episode.ToTable("alert_episodes");
            episode.HasKey(e => e.Id);
            episode.Property(e => e.Id).ValueGeneratedNever();
            episode.Property(e => e.Source).HasMaxLength(ExternalRef.SourceMaxLength);
            episode.Property(e => e.AlertKey).HasMaxLength(ExternalRef.ExternalIdMaxLength);
            episode.Property(e => e.ExternalId).HasMaxLength(ExternalRef.ExternalIdMaxLength);
            episode.HasIndex(e => new { e.Source, e.ExternalId }).IsUnique();
            episode.HasIndex(e => new { e.Source, e.AlertKey, e.OpenedAt });
            episode.HasOne<WorkItem>().WithMany().HasForeignKey(e => e.WorkItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExternalRef>(reference =>
        {
            reference.ToTable("external_refs");
            reference.HasKey(r => r.Id);
            reference.Property(r => r.Id).ValueGeneratedNever();
            reference.Property(r => r.Source).HasMaxLength(ExternalRef.SourceMaxLength);
            reference.Property(r => r.ExternalId).HasMaxLength(ExternalRef.ExternalIdMaxLength);

            // One item per id in each source, and one id per source on each item.
            reference.HasIndex(r => new { r.Source, r.ExternalId }).IsUnique();
            reference.HasIndex(r => new { r.WorkItemId, r.Source }).IsUnique();
            reference.HasOne<WorkItem>().WithMany().HasForeignKey(r => r.WorkItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Note>(note =>
        {
            note.ToTable("notes");
            note.HasKey(n => n.Id);
            note.Property(n => n.Id).ValueGeneratedNever();
            note.Property(n => n.Body).HasMaxLength(Note.BodyMaxLength);
            note.Property(n => n.Visibility).HasConversion<string>().HasMaxLength(32);
            note.Property(n => n.AuthorRule).HasMaxLength(Note.RuleKeyMaxLength);

            // Ids are UUIDv7, so (work item, id) serves the journal newest first.
            note.HasIndex(n => new { n.WorkItemId, n.Id });
            note.HasOne<WorkItem>().WithMany().HasForeignKey(n => n.WorkItemId).OnDelete(DeleteBehavior.Cascade);

            // Chats go with their work item, as notes do. SQL Server refuses a second cascade to the same table.
            note.HasOne<Chat>().WithMany().HasForeignKey(n => n.ChatId).OnDelete(DeleteBehavior.NoAction);
            note.HasIndex(n => new { n.ChatId, n.ChatSequence }).IsUnique().HasFilter("chat_id IS NOT NULL");
        });

        modelBuilder.Entity<Attachment>(file =>
        {
            file.ToTable("attachments");
            file.HasKey(a => a.Id);
            file.Property(a => a.Id).ValueGeneratedNever();
            file.Property(a => a.FileName).HasMaxLength(Attachment.FileNameMaxLength);
            file.Property(a => a.Sha256).HasMaxLength(64);
            file.Property(a => a.Visibility).HasConversion<string>().HasMaxLength(32);
            file.HasIndex(a => new { a.WorkItemId, a.Id });
            file.HasOne<WorkItem>().WithMany().HasForeignKey(a => a.WorkItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Watcher>(watcher =>
        {
            watcher.ToTable("watchers");
            watcher.HasKey(w => w.Id);
            watcher.Property(w => w.Id).ValueGeneratedNever();
            watcher.HasIndex(w => new { w.WorkItemId, w.PersonId }).IsUnique();
            watcher.HasIndex(w => new { w.PersonId, w.WorkItemId });
            watcher.HasOne<WorkItem>().WithMany().HasForeignKey(w => w.WorkItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TeamAssignment>(team =>
        {
            team.ToTable("team_assignments");
            team.HasKey(t => t.GroupId);
            team.Property(t => t.GroupId).ValueGeneratedNever();
            team.Property(t => t.Mode).HasConversion<string>().HasMaxLength(32);
        });

        modelBuilder.Entity<AssignmentPause>(pause =>
        {
            pause.ToTable("assignment_pauses");
            pause.HasKey(p => p.PersonId);
            pause.Property(p => p.PersonId).ValueGeneratedNever();
        });

        modelBuilder.Entity<RecurringTicket>(recurring =>
        {
            recurring.ToTable("recurring_tickets");
            recurring.HasKey(r => r.Id);
            recurring.Property(r => r.Id).ValueGeneratedNever();
            recurring.Property(r => r.Name).HasMaxLength(RecurringTicket.NameMaxLength);
            recurring.Property(r => r.Ticket).HasJsonbConversion();
            recurring.Property(r => r.Recurrence)
                .HasConversion(
                    v => JsonSerializer.Serialize(v, StageJson),
                    v => JsonSerializer.Deserialize<Recurrence>(v, StageJson)!,
                    new ValueComparer<Recurrence>(
                        (a, b) => JsonSerializer.Serialize(a, StageJson) == JsonSerializer.Serialize(b, StageJson),
                        v => JsonSerializer.Serialize(v, StageJson).GetHashCode(StringComparison.Ordinal),
                        v => v))
                .HasColumnType("jsonb");
            recurring.Property(r => r.Version).IsRowVersion();
            recurring.HasIndex(r => r.Name).IsUnique();
        });

        modelBuilder.Entity<RecurringTicketState>(state =>
        {
            state.ToTable("recurring_ticket_states");
            state.HasKey(s => s.RecurringTicketId);
            state.Property(s => s.RecurringTicketId).ValueGeneratedNever();
            state.Property(s => s.LastProblem).HasMaxLength(RecurringTicketState.ProblemMaxLength);
            state.Property(s => s.Version).IsRowVersion();
            state.HasOne<RecurringTicket>().WithOne().HasForeignKey<RecurringTicketState>(s => s.RecurringTicketId).OnDelete(DeleteBehavior.Cascade);
            state.HasIndex(s => s.NextRunAt);
        });

        modelBuilder.Entity<SavedReport>(report =>
        {
            report.ToTable("saved_reports");
            report.HasKey(r => r.Id);
            report.Property(r => r.Id).ValueGeneratedNever();
            report.Property(r => r.Name).HasMaxLength(SavedReport.NameMaxLength);
            report.Property(r => r.Description).HasMaxLength(SavedReport.DescriptionMaxLength);

            // A record of plain values, so it compares and copies itself.
            report.Property(r => r.Definition)
                .HasConversion(v => JsonSerializer.Serialize(v, StageJson), v => JsonSerializer.Deserialize<ReportDefinition>(v, StageJson)!)
                .HasColumnType("jsonb");
            report.PrimitiveCollection(r => r.Roles).HasDefaultValueSql("'{}'");
            report.Property(r => r.Version).IsRowVersion();
            report.HasIndex(r => r.OwnerId);
            report.HasIndex(r => r.IsShared);
        });

        modelBuilder.Entity<Dashboard>(dashboard =>
        {
            dashboard.ToTable("dashboards");
            dashboard.HasKey(d => d.Id);
            dashboard.Property(d => d.Id).ValueGeneratedNever();
            dashboard.Property(d => d.Name).HasMaxLength(SavedReport.NameMaxLength);
            dashboard.Property(d => d.Description).HasMaxLength(SavedReport.DescriptionMaxLength);
            dashboard.Property(d => d.Tiles)
                .HasConversion(v => JsonSerializer.Serialize(v, StageJson), v => JsonSerializer.Deserialize<List<DashboardTile>>(v, StageJson) ?? new List<DashboardTile>(), JsonComparer<DashboardTile>())
                .HasColumnType("jsonb");
            dashboard.PrimitiveCollection(d => d.Roles).HasDefaultValueSql("'{}'");
            dashboard.Property(d => d.Version).IsRowVersion();
            dashboard.HasIndex(d => d.OwnerId);
            dashboard.HasIndex(d => d.IsShared);
        });

        modelBuilder.Entity<HomePage>(home =>
        {
            home.ToTable("home_pages");
            home.HasKey(h => h.PersonId);
            home.Property(h => h.PersonId).ValueGeneratedNever();
            home.HasOne<Dashboard>().WithMany().HasForeignKey(h => h.DashboardId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Chat>(chat =>
        {
            chat.ToTable("chats");
            chat.HasKey(c => c.Id);
            chat.Property(c => c.Id).ValueGeneratedNever();
            chat.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
            chat.Property(c => c.EndReason).HasConversion<string>().HasMaxLength(20);

            // One open chat for a work item, and one for a requester.
            chat.HasIndex(c => c.WorkItemId, "ix_chats_open_work_item").IsUnique().HasFilter("ended_at IS NULL");
            chat.HasIndex(c => c.RequesterId, "ix_chats_open_requester").IsUnique().HasFilter("ended_at IS NULL");
            chat.HasIndex(c => new { c.WorkItemId, c.StartedAt });
            chat.HasOne<WorkItem>().WithMany().HasForeignKey(c => c.WorkItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ChatTeam>(team =>
        {
            team.ToTable("chat_teams");
            team.HasKey(t => t.GroupId);
            team.Property(t => t.GroupId).ValueGeneratedNever();
        });

        modelBuilder.Entity<ChatAvailability>(available =>
        {
            available.ToTable("chat_availability");
            available.HasKey(a => a.PersonId);
            available.Property(a => a.PersonId).ValueGeneratedNever();
        });

        modelBuilder.Entity<Release>(release =>
        {
            release.ToTable("releases");
            release.HasKey(r => r.Id);
            release.Property(r => r.Id).ValueGeneratedNever();
            release.Property(r => r.Name).HasMaxLength(Release.NameMaxLength);
            release.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            release.Property(r => r.Description).HasMaxLength(Release.DescriptionMaxLength);
            release.Property(r => r.Plan).HasMaxLength(Release.PlanMaxLength);
            release.Property(r => r.Version).IsRowVersion();
        });

        modelBuilder.Entity<ReleaseChange>(change =>
        {
            change.ToTable("release_changes");
            change.HasKey(c => c.Id);
            change.Property(c => c.Id).ValueGeneratedNever();
            change.HasIndex(c => c.ReleaseId);
            change.HasIndex(c => c.WorkItemId).IsUnique();
            change.HasOne<Release>().WithMany().HasForeignKey(c => c.ReleaseId).OnDelete(DeleteBehavior.Cascade);
            change.HasOne<WorkItem>().WithMany().HasForeignKey(c => c.WorkItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TimeEntry>(entry =>
        {
            entry.ToTable("time_entries");
            entry.HasKey(t => t.Id);
            entry.Property(t => t.Id).ValueGeneratedNever();
            entry.Property(t => t.Comment).HasMaxLength(TimeEntry.CommentMaxLength);
            entry.HasIndex(t => t.WorkItemId);
            entry.HasIndex(t => t.WorkedOn);
            entry.HasOne<WorkItem>().WithMany().HasForeignKey(t => t.WorkItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SurveyAnswer>(answer =>
        {
            answer.ToTable("survey_answers");
            answer.HasKey(a => a.Id);
            answer.Property(a => a.Id).ValueGeneratedNever();
            answer.Property(a => a.Comment).HasMaxLength(SurveyAnswer.CommentMaxLength);
            answer.HasIndex(a => a.WorkItemId).IsUnique();
            answer.HasIndex(a => a.AnsweredAt);
            answer.HasOne<WorkItem>().WithMany().HasForeignKey(a => a.WorkItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AttachmentContent>(content =>
        {
            content.ToTable("attachment_contents");
            content.HasKey(c => c.Id);
            content.Property(c => c.Id).ValueGeneratedNever();
            content.HasOne<Attachment>().WithOne().HasForeignKey<AttachmentContent>(c => c.Id).OnDelete(DeleteBehavior.Cascade);
        });

        // Search text lives in stored generated columns so the domain model stays free of it. Only Postgres
        // has them; unit tests on the in-memory provider skip search (EF caches a model per provider).
        if (Database.IsNpgsql())
        {
            modelBuilder.Entity<WorkItem>(item =>
            {
                item.Property<NpgsqlTsVector>(SearchVector)
                    .HasComputedColumnSql("to_tsvector('simple', title || ' ' || coalesce(description, ''))", stored: true);
                item.HasIndex(SearchVector).HasMethod("GIN");
            });
            modelBuilder.Entity<Note>(note =>
            {
                note.Property<NpgsqlTsVector>(SearchVector).HasComputedColumnSql("to_tsvector('simple', body)", stored: true);
                note.HasIndex(SearchVector).HasMethod("GIN");
            });
        }
        else if (Database.IsSqlServer())
        {
            modelBuilder.HasSqlServerSearchText<WorkItem>("concat(title, N' ', description)");
            modelBuilder.HasSqlServerSearchText<Note>("body");
        }
    }

    private static readonly JsonSerializerOptions StageJson = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static void ConfigureEscalations(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<EscalationDestination>(destination =>
        {
            destination.ToTable("escalation_destinations");
            destination.HasKey(d => d.Id);
            destination.Property(d => d.Id).ValueGeneratedNever();
            destination.Property(d => d.ClientId).HasMaxLength(ExternalRef.SourceMaxLength);
            destination.Property(d => d.Key).HasMaxLength(EscalationDestination.KeyMaxLength);
            destination.Property(d => d.Name).HasMaxLength(EscalationDestination.NameMaxLength);
            destination.HasIndex(d => new { d.ClientId, d.Key }).IsUnique();
        });

        modelBuilder.Entity<Escalation>(escalation =>
        {
            escalation.ToTable("escalations");
            escalation.HasKey(e => e.Id);
            escalation.Property(e => e.Id).ValueGeneratedNever();
            escalation.Property(e => e.Title).HasMaxLength(Escalation.TitleMaxLength);
            escalation.Property(e => e.Description).HasMaxLength(Escalation.DescriptionMaxLength);
            escalation.Property(e => e.Status).HasConversion<string>().HasMaxLength(32);
            escalation.Property(e => e.Problem).HasMaxLength(Escalation.ProblemMaxLength);
            escalation.Property(e => e.IssueId).HasMaxLength(EscalatedIssue.IdMaxLength);
            escalation.Property(e => e.IssueKey).HasMaxLength(EscalatedIssue.KeyMaxLength);
            escalation.Property(e => e.IssueUrl).HasMaxLength(EscalatedIssue.UrlMaxLength);
            escalation.Property(e => e.IssueStatus).HasMaxLength(EscalatedIssue.StatusMaxLength);
            escalation.Property(e => e.IssueState).HasConversion<string>().HasMaxLength(32);
            escalation.Property(e => e.Version).IsRowVersion();
            escalation.Ignore(e => e.Issue);
            escalation.HasIndex(e => new { e.WorkItemId, e.Id });
            escalation.HasIndex(e => new { e.DestinationId, e.Status, e.Id });

            // A double click can't send the same item to the same place twice.
            escalation.HasIndex(e => new { e.WorkItemId, e.DestinationId }).IsUnique().HasFilter("status = 'Pending'").HasDatabaseName("ix_escalations_one_pending");
            escalation.HasOne<WorkItem>().WithMany().HasForeignKey(e => e.WorkItemId).OnDelete(DeleteBehavior.Cascade);
            escalation.HasOne<EscalationDestination>().WithMany().HasForeignKey(e => e.DestinationId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureCatalog(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CatalogItem>(item =>
        {
            item.ToTable("catalog_items");
            item.HasKey(c => c.Id);
            item.Property(c => c.Id).ValueGeneratedNever();
            item.Property(c => c.Key).HasMaxLength(CatalogItem.KeyMaxLength);
            item.Property(c => c.Name).HasMaxLength(CatalogItem.NameMaxLength);
            item.Property(c => c.Summary).HasMaxLength(CatalogItem.SummaryMaxLength);
            item.Property(c => c.Description).HasMaxLength(CatalogItem.DescriptionMaxLength);
            item.Property(c => c.Category).HasMaxLength(63);
            item.Property(c => c.Icon).HasMaxLength(CatalogItem.IconMaxLength);
            item.Property(c => c.TypeKey).HasMaxLength(63);
            item.Property(c => c.Questions)
                .HasConversion(v => JsonSerializer.Serialize(v, StageJson), v => JsonSerializer.Deserialize<List<CatalogQuestion>>(v, StageJson) ?? new List<CatalogQuestion>(), JsonComparer<CatalogQuestion>())
                .HasColumnType("jsonb");
            item.Property(c => c.Tasks)
                .HasConversion(v => JsonSerializer.Serialize(v, StageJson), v => JsonSerializer.Deserialize<List<CatalogTask>>(v, StageJson) ?? new List<CatalogTask>(), JsonComparer<CatalogTask>())
                .HasColumnType("jsonb")
                .HasDefaultValueSql("'[]'::jsonb");
            item.Property(c => c.Version).IsRowVersion();
            item.HasIndex(c => c.Key).IsUnique();

            // A policy can't be deleted from under an item: its requests would lose their approval.
            item.HasOne<ApprovalPolicy>().WithMany().HasForeignKey(c => c.ApprovalPolicyId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FulfilmentStep>(step =>
        {
            step.ToTable("fulfilment_steps");
            step.HasKey(s => s.Id);
            step.Property(s => s.Id).ValueGeneratedNever();
            step.Property(s => s.Title).HasMaxLength(CatalogTask.TitleMaxLength);
            step.Property(s => s.Description).HasMaxLength(CatalogTask.DescriptionMaxLength);
            step.Property(s => s.Problem).HasMaxLength(FulfilmentStep.ProblemMaxLength);
            step.Property(s => s.Version).IsRowVersion();
            step.Ignore(s => s.Status);
            step.HasIndex(s => new { s.WorkItemId, s.Position }).IsUnique();
            step.HasIndex(s => s.TaskId).IsUnique();
            step.HasOne<WorkItem>().WithMany().HasForeignKey(s => s.WorkItemId).OnDelete(DeleteBehavior.Cascade);
            step.HasOne<WorkItem>().WithMany().HasForeignKey(s => s.TaskId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<CatalogRequest>(request =>
        {
            request.ToTable("catalog_requests");
            request.HasKey(r => r.WorkItemId);
            request.Property(r => r.WorkItemId).ValueGeneratedNever();
            request.Property(r => r.ItemKey).HasMaxLength(CatalogItem.KeyMaxLength);
            request.Property(r => r.ItemName).HasMaxLength(CatalogItem.NameMaxLength);
            request.Property(r => r.Answers)
                .HasConversion(v => JsonSerializer.Serialize(v, StageJson), v => JsonSerializer.Deserialize<List<CatalogAnswer>>(v, StageJson) ?? new List<CatalogAnswer>(), JsonComparer<CatalogAnswer>())
                .HasColumnType("jsonb");
            request.HasIndex(r => r.ApprovalPolicyId);
            request.HasOne<WorkItem>().WithOne().HasForeignKey<CatalogRequest>(r => r.WorkItemId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>Compares lists by their JSON, since their records hold lists and nodes that only compare by reference.</summary>
    private static ValueComparer<List<T>> JsonComparer<T>() => new(
        (a, b) => JsonSerializer.Serialize(a, StageJson) == JsonSerializer.Serialize(b, StageJson),
        v => JsonSerializer.Serialize(v, StageJson).GetHashCode(StringComparison.Ordinal),
        v => JsonSerializer.Deserialize<List<T>>(JsonSerializer.Serialize(v, StageJson), StageJson)!);

    private static void ConfigureApprovals(ModelBuilder modelBuilder)
    {
        var stages = new ValueComparer<List<ApprovalStage>>(
            (a, b) => a != null && b != null && a.SequenceEqual(b),
            c => c.Aggregate(0, (hash, stage) => HashCode.Combine(hash, stage.GetHashCode())),
            c => c.ToList());

        modelBuilder.Entity<ApprovalPolicy>(policy =>
        {
            policy.ToTable("approval_policies");
            policy.HasKey(p => p.Id);
            policy.Property(p => p.Id).ValueGeneratedNever();
            policy.Property(p => p.Key).HasMaxLength(ApprovalPolicy.KeyMaxLength);
            policy.Property(p => p.Name).HasMaxLength(ApprovalPolicy.NameMaxLength);
            policy.Property(p => p.Description).HasMaxLength(ApprovalPolicy.DescriptionMaxLength);
            policy.Property(p => p.CoreTypeKey).HasMaxLength(63);
            policy.Property(p => p.ChangeType).HasMaxLength(63);
            policy.Property(p => p.Stages)
                .HasConversion(v => JsonSerializer.Serialize(v, StageJson), v => JsonSerializer.Deserialize<List<ApprovalStage>>(v, StageJson) ?? new List<ApprovalStage>(), stages)
                .HasColumnType("jsonb");
            policy.Property(p => p.Version).IsRowVersion();
            policy.HasIndex(p => p.Key).IsUnique();

            // One active policy per change type, so which one applies is never ambiguous.
            policy.HasIndex(p => new { p.CoreTypeKey, p.ChangeType }).IsUnique().HasFilter("is_active").HasDatabaseName("ix_approval_policies_one_active");
            policy.HasData(ApprovalPolicySeed.Policies);
        });

        modelBuilder.Entity<WorkItemCommand>(action =>
        {
            action.ToTable("work_item_commands");
            action.HasKey(a => a.Id);
            action.Property(a => a.Id).ValueGeneratedNever();
            action.Property(a => a.Key).HasMaxLength(WorkItemCommand.KeyMaxLength);
            action.Property(a => a.TypeKey).HasMaxLength(63);
            action.Property(a => a.Name).HasMaxLength(WorkItemCommand.NameMaxLength);
            action.Property(a => a.Patch).HasJsonbConversion();
            action.PrimitiveCollection(a => a.Roles).HasDefaultValueSql("'{}'");
            action.Property(a => a.NoteTemplate).HasMaxLength(WorkItemCommand.NoteMaxLength);
            action.Property(a => a.NoteVisibility).HasConversion<string>().HasMaxLength(32).HasDefaultValue(NoteVisibility.Internal);
            action.Property(a => a.Version).IsRowVersion();
            action.HasIndex(a => a.Key).IsUnique();
            action.HasIndex(a => new { a.TypeKey, a.Order });
        });

        modelBuilder.Entity<SavedView>(view =>
        {
            view.ToTable("saved_views");
            view.HasKey(v => v.Id);
            view.Property(v => v.Id).ValueGeneratedNever();
            view.Property(v => v.Name).HasMaxLength(SavedView.NameMaxLength);
            view.Property(v => v.Filter).HasMaxLength(Application.WorkItemFilter.MaxLength);
            view.Property(v => v.Search).HasMaxLength(Application.WorkItemService.SearchMaxLength);
            view.Property(v => v.Sort).HasMaxLength(SavedView.FieldMaxLength);
            view.Property(v => v.GroupBy).HasMaxLength(SavedView.FieldMaxLength);
            view.Property(v => v.Columns).HasMaxLength(People.Contracts.ListColumns.StoredMaxLength);
            view.HasIndex(v => new { v.OwnerId, v.Name }).IsUnique();
        });

        modelBuilder.Entity<Approval>(approval =>
        {
            approval.ToTable("approvals");
            approval.HasKey(a => a.Id);
            approval.Property(a => a.Id).ValueGeneratedNever();
            approval.Property(a => a.PolicyKey).HasMaxLength(ApprovalPolicy.KeyMaxLength);
            approval.Property(a => a.PolicyName).HasMaxLength(ApprovalPolicy.NameMaxLength);
            approval.Property(a => a.RequestComment).HasMaxLength(Approval.CommentMaxLength);
            approval.Property(a => a.Status).HasConversion<string>().HasMaxLength(32);
            approval.Property(a => a.Stages)
                .HasConversion(v => JsonSerializer.Serialize(v, StageJson), v => JsonSerializer.Deserialize<List<ApprovalStage>>(v, StageJson) ?? new List<ApprovalStage>(), stages)
                .HasColumnType("jsonb");
            approval.Property(a => a.Version).IsRowVersion();
            approval.HasIndex(a => new { a.WorkItemId, a.Id });

            // At most one pending approval per item, enforced by the database against concurrent requests.
            approval.HasIndex(a => a.WorkItemId).IsUnique().HasFilter("status = 'Pending'").HasDatabaseName("ix_approvals_one_pending");
            approval.HasOne<WorkItem>().WithMany().HasForeignKey(a => a.WorkItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApprovalApprover>(approver =>
        {
            approver.ToTable("approval_approvers");
            approver.HasKey(a => a.Id);
            approver.Property(a => a.Id).ValueGeneratedNever();
            approver.HasIndex(a => new { a.ApprovalId, a.Stage, a.PersonId }).IsUnique();

            // Serves "approvals waiting for me".
            approver.HasIndex(a => a.PersonId);
            approver.HasOne<Approval>().WithMany().HasForeignKey(a => a.ApprovalId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApprovalDecision>(decision =>
        {
            decision.ToTable("approval_decisions");
            decision.HasKey(d => d.Id);
            decision.Property(d => d.Id).ValueGeneratedNever();
            decision.Property(d => d.Verdict).HasConversion<string>().HasMaxLength(32);
            decision.Property(d => d.Comment).HasMaxLength(Approval.CommentMaxLength);
            decision.HasIndex(d => new { d.ApprovalId, d.Stage, d.PersonId }).IsUnique();
            decision.HasOne<Approval>().WithMany().HasForeignKey(d => d.ApprovalId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class ServiceDeskDbContextDesignTimeFactory : IDesignTimeDbContextFactory<ServiceDeskDbContext>
{
    public ServiceDeskDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<ServiceDeskDbContext>(ServiceDeskDbContext.SchemaName));
}
