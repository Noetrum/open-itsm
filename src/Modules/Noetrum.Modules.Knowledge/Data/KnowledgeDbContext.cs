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
    public const string SearchVector = "SearchVector";

    public DbSet<Article> Articles => Set<Article>();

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
            a.Property(x => x.Summary).HasMaxLength(Article.SummaryMaxLength);
            a.Property(x => x.Body).HasMaxLength(Article.BodyMaxLength);
            a.Property(x => x.Audience).HasConversion<string>().HasMaxLength(16);
            a.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            a.Property(x => x.Version).IsRowVersion();
            a.HasIndex(x => x.Number).IsUnique();
            a.HasIndex(x => new { x.Status, x.Audience });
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
    }
}

internal sealed class KnowledgeDbContextDesignTimeFactory : IDesignTimeDbContextFactory<KnowledgeDbContext>
{
    public KnowledgeDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<KnowledgeDbContext>(KnowledgeDbContext.SchemaName));
}
