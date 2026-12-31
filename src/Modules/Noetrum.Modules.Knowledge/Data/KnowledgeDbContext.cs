using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.Knowledge.Domain;
using Noetrum.Persistence;
using NpgsqlTypes;

namespace Noetrum.Modules.Knowledge.Data;

public sealed class KnowledgeDbContext(DbContextOptions<KnowledgeDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "knowledge";
    public const string NumberSequence = "article_number_seq";
    public const string SearchVector = TextSearch.Column;

    public DbSet<Article> Articles => Set<Article>();

    public DbSet<ArticleRevision> Revisions => Set<ArticleRevision>();

    public DbSet<ArticleWorkItemLink> WorkItemLinks => Set<ArticleWorkItemLink>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasSequence<long>(NumberSequence);

        modelBuilder.Entity<Article>(a =>
        {
            a.ToTable("articles");
            a.HasKey(x => x.Id);
            a.Property(x => x.Id).ValueGeneratedNever();
            a.Property(x => x.Number).HasDefaultValueSql($"nextval('{SchemaName}.{NumberSequence}')");
            a.Property(x => x.Title).HasMaxLength(Article.TitleMaxLength);
            a.Property(x => x.CategoryKey).HasMaxLength(Article.CategoryKeyMaxLength);
            a.HasIndex(x => x.CategoryKey);
            a.Property(x => x.Summary).HasMaxLength(Article.SummaryMaxLength);
            a.Property(x => x.Body).HasMaxLength(Article.BodyMaxLength);
            a.Property(x => x.Audience).HasConversion<string>().HasMaxLength(16);
            a.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            a.Property(x => x.Version).IsRowVersion();
            a.HasIndex(x => x.Number).IsUnique();
            a.HasIndex(x => new { x.Status, x.Audience });
        });

        modelBuilder.Entity<ArticleRevision>(r =>
        {
            r.ToTable("article_revisions");
            r.HasKey(x => x.Id);
            r.Property(x => x.Id).ValueGeneratedNever();
            r.Property(x => x.Title).HasMaxLength(Article.TitleMaxLength);
            r.Property(x => x.CategoryKey).HasMaxLength(Article.CategoryKeyMaxLength);
            r.Property(x => x.Summary).HasMaxLength(Article.SummaryMaxLength);
            r.Property(x => x.Body).HasMaxLength(Article.BodyMaxLength);
            r.Property(x => x.Audience).HasConversion<string>().HasMaxLength(16);
            r.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            r.Property(x => x.Version).IsRowVersion();
            r.Ignore(x => x.IsOpen);
            r.HasOne<Article>().WithMany().HasForeignKey(x => x.ArticleId).OnDelete(DeleteBehavior.Cascade);
            r.HasIndex(x => new { x.ArticleId, x.Number }).IsUnique();

            // At most one open revision per article, enforced by the database against concurrent starts.
            r.HasIndex(x => x.ArticleId).IsUnique().HasFilter("status IN ('Draft', 'InReview')").HasDatabaseName("ix_article_revisions_one_open");
        });

        // Work items live in another module, so only the article end has a foreign key. Deleting a draft removes its links.
        modelBuilder.Entity<ArticleWorkItemLink>(l =>
        {
            l.ToTable("work_item_links");
            l.HasKey(x => x.Id);
            l.Property(x => x.Id).ValueGeneratedNever();
            l.HasIndex(x => new { x.WorkItemId, x.ArticleId }).IsUnique();
            l.HasIndex(x => x.ArticleId);
            l.HasOne<Article>().WithMany().HasForeignKey(x => x.ArticleId).OnDelete(DeleteBehavior.Cascade);
        });

        // Search vectors exist only in Postgres; unit tests use the in-memory provider.
        if (Database.IsNpgsql())
        {
            modelBuilder.Entity<Article>(a =>
            {
                // Title words weigh most, then the summary, then the body.
                a.Property<NpgsqlTsVector>(SearchVector).HasComputedColumnSql(
                    "setweight(to_tsvector('simple', title), 'A') || setweight(to_tsvector('simple', coalesce(summary, '')), 'B') || setweight(to_tsvector('simple', body), 'C')",
                    stored: true);
                a.HasIndex(SearchVector).HasMethod("GIN");
            });
        }
        else if (Database.IsSqlServer())
        {
            modelBuilder.HasSqlServerSearchText<Article>("concat(title, N' ', summary, N' ', body)");
        }
    }
}

internal sealed class KnowledgeDbContextDesignTimeFactory : IDesignTimeDbContextFactory<KnowledgeDbContext>
{
    public KnowledgeDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<KnowledgeDbContext>(KnowledgeDbContext.SchemaName));
}
