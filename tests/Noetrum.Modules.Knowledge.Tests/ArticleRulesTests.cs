using Noetrum.Authorization;
using Noetrum.Modules.Knowledge.Application;
using Noetrum.Modules.Knowledge.Domain;

namespace Noetrum.Modules.Knowledge.Tests;

public sealed class ArticleRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 9, 0, 0, TimeSpan.Zero);
    private static readonly EffectivePermissions Reader = EffectivePermissions.FromRoles([BuiltInRoles.SelfService]);
    private static readonly EffectivePermissions Writer = EffectivePermissions.FromRoles([BuiltInRoles.SelfService, BuiltInRoles.Agent]);
    private static readonly EffectivePermissions Publisher = EffectivePermissions.FromRoles([BuiltInRoles.SelfService, BuiltInRoles.KnowledgeManager]);

    private static Article Make(ArticleAudience audience, ArticleStatus status)
    {
        var article = new Article(Guid.CreateVersion7(Now), $"{audience} {status}", null, "Body", audience, Guid.NewGuid(), Now);
        if (status == ArticleStatus.InReview)
        {
            article.SetReview(inReview: true, Guid.NewGuid(), Now);
        }
        else if (status != ArticleStatus.Draft)
        {
            article.Publish(Guid.NewGuid(), Now);
        }

        if (status == ArticleStatus.Retired)
        {
            article.Retire(Guid.NewGuid(), Now);
        }

        return article;
    }

    private static readonly Article[] All =
    [
        .. from audience in Enum.GetValues<ArticleAudience>()
           from status in Enum.GetValues<ArticleStatus>()
           select Make(audience, status),
    ];

    [Fact]
    public void Readers_see_only_published_public_articles()
    {
        var visible = ArticleAccess.Visible(All.AsQueryable(), Reader).ToList();
        Assert.Equal("Public Published", Assert.Single(visible).Title);
    }

    [Fact]
    public void Writers_and_publishers_see_everything_and_callers_without_kb_read_see_nothing()
    {
        Assert.Equal(All.Length, ArticleAccess.Visible(All.AsQueryable(), Writer).Count());
        Assert.Equal(All.Length, ArticleAccess.Visible(All.AsQueryable(), Publisher).Count());
        Assert.Empty(ArticleAccess.Visible(All.AsQueryable(), EffectivePermissions.None));
    }

    [Fact]
    public void Writers_edit_their_own_drafts_but_only_publishers_change_others_or_what_readers_see()
    {
        var draft = Make(ArticleAudience.Internal, ArticleStatus.Draft);
        Assert.Null(ArticleAccess.CannotEdit(draft, Writer, draft.AuthorId));
        Assert.NotNull(ArticleAccess.CannotEdit(draft, Writer, Guid.NewGuid()));
        Assert.Null(ArticleAccess.CannotEdit(draft, Publisher, Guid.NewGuid()));
        Assert.NotNull(ArticleAccess.CannotEdit(draft, Reader, draft.AuthorId));

        var inReview = Make(ArticleAudience.Internal, ArticleStatus.InReview);
        Assert.NotNull(ArticleAccess.CannotEdit(inReview, Writer, inReview.AuthorId));
        Assert.Null(ArticleAccess.CannotEdit(inReview, Publisher, Guid.NewGuid()));
        foreach (var status in new[] { ArticleStatus.Published, ArticleStatus.Retired })
        {
            var article = Make(ArticleAudience.Public, status);
            Assert.NotNull(ArticleAccess.CannotEdit(article, Writer, article.AuthorId));
            Assert.Null(ArticleAccess.CannotEdit(article, Publisher, Guid.NewGuid()));
        }
    }

    [Fact]
    public void Restoring_a_retired_article_clears_its_retirement()
    {
        var article = Make(ArticleAudience.Public, ArticleStatus.Retired);
        Assert.NotNull(article.RetiredAt);
        article.Publish(Guid.NewGuid(), Now.AddDays(1));
        Assert.Equal((ArticleStatus.Published, null, Now.AddDays(1)), (article.Status, article.RetiredAt, article.PublishedAt));
    }

    [Theory]
    [InlineData("  Title  ", " Summary ", " Body\r\nline ", "Title", "Summary", "Body\nline")]
    [InlineData("Title", "   ", "Body\twith tab", "Title", null, "Body\twith tab")]
    public void Valid_text_is_trimmed_and_normalized(string title, string summary, string body, string expectedTitle, string? expectedSummary, string expectedBody)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var cleaned = ArticleService.Validate(title, summary, body, errors);
        Assert.Empty(errors);
        Assert.Equal((expectedTitle, expectedSummary, expectedBody), cleaned);
    }

    [Theory]
    [InlineData(null, null, "Body", "title")]
    [InlineData("Line\nbreak", null, "Body", "title")]
    [InlineData("Title", "Bell\u0007", "Body", "summary")]
    [InlineData("Title", null, "   ", "body")]
    [InlineData("Title", null, "NUL\u0000", "body")]
    public void Invalid_text_is_reported_by_field(string? title, string? summary, string? body, string field)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        ArticleService.Validate(title, summary, body, errors);
        Assert.Equal([field], errors.Keys);
    }

    [Fact]
    public void Lengths_are_limited()
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        ArticleService.Validate(new string('t', Article.TitleMaxLength + 1), new string('s', Article.SummaryMaxLength + 1), new string('b', Article.BodyMaxLength + 1), errors);
        Assert.Equal(["body", "summary", "title"], errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("KB000042", Article.FormatNumber(42));
    }
}
