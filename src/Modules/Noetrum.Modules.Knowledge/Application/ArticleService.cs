using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Knowledge.Data;
using Noetrum.Modules.Knowledge.Domain;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.People.Contracts;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using NpgsqlTypes;

namespace Noetrum.Modules.Knowledge.Application;

/// <summary>Knowledge articles: list and search, read, write drafts, publish, retire. See <see cref="ArticleAccess"/>.</summary>
public sealed partial class ArticleService(
    KnowledgeDbContext db,
    ICurrentCaller caller,
    ICurrentPerson currentPerson,
    IDirectory directory,
    IValueListReader lists,
    TimeProvider timeProvider,
    ILogger<ArticleService> logger)
{
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 100;
    public const int SearchMaxLength = 200;

    public async Task<KnowledgeResult<ArticlePage>> ListAsync(ArticleQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var take = query.Limit ?? DefaultPageSize;
        if (take is < 1 or > MaxPageSize)
        {
            return KnowledgeError.Invalid("limit", $"Limit must be between 1 and {MaxPageSize}.");
        }

        var text = query.Q?.Trim();
        if (text is { Length: > SearchMaxLength })
        {
            return KnowledgeError.Invalid("q", $"Search text can be at most {SearchMaxLength} characters.");
        }

        if (text is not null && text.Any(char.IsControl))
        {
            return KnowledgeError.Invalid("q", "Search text can't contain control characters.");
        }

        var permissions = (await caller.GetAsync(cancellationToken)).Permissions;
        var articles = ArticleAccess.Visible(db.Articles.AsNoTracking(), permissions);
        if (query.Status is { } status)
        {
            articles = articles.Where(a => a.Status == status);
        }

        if (query.Audience is { } audience)
        {
            articles = articles.Where(a => a.Audience == audience);
        }

        if (!string.IsNullOrEmpty(query.Category))
        {
            articles = articles.Where(a => a.CategoryKey == query.Category);
        }

        if (!string.IsNullOrEmpty(text))
        {
            // The best matches, most relevant first; searches aren't paged.
            var hits = await articles
                .Where(a => EF.Property<NpgsqlTsVector>(a, KnowledgeDbContext.SearchVector).Matches(EF.Functions.WebSearchToTsQuery("simple", text)))
                .OrderByDescending(a => EF.Property<NpgsqlTsVector>(a, KnowledgeDbContext.SearchVector).Rank(EF.Functions.WebSearchToTsQuery("simple", text)))
                .ThenByDescending(a => a.Id)
                .Take(take)
                .Select(Summary)
                .ToListAsync(cancellationToken);
            return new ArticlePage([.. hits.Select(h => h.ToDto())], null);
        }

        if (query.Before is { } before)
        {
            articles = articles.Where(a => a.Id < before);
        }

        var page = await articles.OrderByDescending(a => a.Id).Take(take + 1).Select(Summary).ToListAsync(cancellationToken);
        return new ArticlePage([.. page.Take(take).Select(r => r.ToDto())], page.Count > take ? page[take - 1].Id : null);
    }

    public async Task<VersionedArticle?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var permissions = (await caller.GetAsync(cancellationToken)).Permissions;
        var article = await ArticleAccess.Visible(db.Articles.AsNoTracking(), permissions).SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        return article is null ? null : await ToVersionedAsync(article, cancellationToken);
    }

    public async Task<KnowledgeResult<VersionedArticle>> CreateAsync(CreateArticleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var (title, summary, body) = Validate(request.Title, request.Summary, request.Body, errors);
        ValidateAudience(request.Audience, errors);
        var category = await CategoryAsync(request.Category, current: null, errors, cancellationToken);
        if (errors.Count > 0)
        {
            return KnowledgeError.Invalid(errors);
        }

        if (await currentPerson.GetAsync(cancellationToken) is not { } person)
        {
            return KnowledgeError.Forbidden("Only signed-in people can write articles.");
        }

        var now = timeProvider.GetUtcNow();
        var article = new Article(OrderedIds.Next(now), title!, summary, body!, request.Audience ?? ArticleAudience.Internal, person.Id, now, category);
        db.Articles.Add(article);
        await db.SaveChangesAsync(cancellationToken);
        LogCreated(logger, article.Id, article.Audience);
        return await ToVersionedAsync(article, cancellationToken);
    }

    public async Task<KnowledgeResult<VersionedArticle>> UpdateAsync(Guid id, UpdateArticleRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (article, person, error) = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (article!.Status == ArticleStatus.Published)
        {
            return KnowledgeError.Conflict("Published articles change through a revision: propose your changes with POST /knowledge/articles/{id}/revisions.");
        }

        if (ArticleAccess.CannotEdit(article, (await caller.GetAsync(cancellationToken)).Permissions, person!.Id) is { } denied)
        {
            return KnowledgeError.Forbidden(denied);
        }

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var (title, summary, body) = Validate(request.Title, request.Summary, request.Body, errors);
        ValidateAudience(request.Audience, errors);
        var category = await CategoryAsync(request.Category, article.CategoryKey, errors, cancellationToken);
        if (errors.Count > 0)
        {
            return KnowledgeError.Invalid(errors);
        }

        article.Edit(title!, summary, body!, request.Audience ?? article.Audience, category, person.Id, timeProvider.GetUtcNow());
        if (await SaveAsync(id, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogUpdated(logger, id, article.Status, article.Audience);
        return await ToVersionedAsync(article, cancellationToken);
    }

    /// <summary>Sends a draft for review. Only its author or a knowledge manager can.</summary>
    public async Task<KnowledgeResult<VersionedArticle>> SubmitAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var (article, person, error) = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (article!.Status != ArticleStatus.Draft)
        {
            return KnowledgeError.Conflict($"Only drafts can be submitted for review; this article is {article.Status}.");
        }

        if (ArticleAccess.CannotEdit(article, (await caller.GetAsync(cancellationToken)).Permissions, person!.Id) is { } denied)
        {
            return KnowledgeError.Forbidden(denied);
        }

        article.SetReview(inReview: true, person.Id, timeProvider.GetUtcNow());
        if (await SaveAsync(id, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogTransitioned(logger, id, article.Status);
        return await ToVersionedAsync(article, cancellationToken);
    }

    /// <summary>Returns an article in review to its author as a draft. The endpoint requires <c>kb.publish</c>.</summary>
    public async Task<KnowledgeResult<VersionedArticle>> ReturnToDraftAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var (article, person, error) = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (article!.Status != ArticleStatus.InReview)
        {
            return KnowledgeError.Conflict($"Only articles in review can be returned to draft; this article is {article.Status}.");
        }

        article.SetReview(inReview: false, person!.Id, timeProvider.GetUtcNow());
        if (await SaveAsync(id, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogTransitioned(logger, id, article.Status);
        return await ToVersionedAsync(article, cancellationToken);
    }

    /// <summary>
    /// Publishes a draft (in review or not: knowledge managers may skip review) or restores a retired article. Each
    /// publish records a published revision. The endpoint requires <c>kb.publish</c>.
    /// </summary>
    public Task<KnowledgeResult<VersionedArticle>> PublishAsync(Guid id, string? ifMatch, CancellationToken cancellationToken) =>
        TransitionAsync(id, ifMatch, ArticleStatus.Published, cancellationToken);

    /// <summary>Retires a published article. The endpoint requires <c>kb.publish</c>.</summary>
    public Task<KnowledgeResult<VersionedArticle>> RetireAsync(Guid id, string? ifMatch, CancellationToken cancellationToken) =>
        TransitionAsync(id, ifMatch, ArticleStatus.Retired, cancellationToken);

    /// <summary>Deletes a draft that was never published; published knowledge is retired instead, so its history stays.</summary>
    public async Task<KnowledgeResult<bool>> DeleteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var (article, person, error) = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (article!.PublishedAt is not null)
        {
            return KnowledgeError.Conflict("Articles that were published can't be deleted. Retire them instead.");
        }

        if (ArticleAccess.CannotEdit(article, (await caller.GetAsync(cancellationToken)).Permissions, person!.Id) is { } denied)
        {
            return KnowledgeError.Forbidden(denied);
        }

        db.Articles.Remove(article);
        if (await SaveAsync(id, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogDeleted(logger, id);
        return true;
    }

    private async Task<KnowledgeResult<VersionedArticle>> TransitionAsync(Guid id, string? ifMatch, ArticleStatus to, CancellationToken cancellationToken)
    {
        var (article, person, error) = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (!(await caller.GetAsync(cancellationToken)).Permissions.Has(CorePermissions.KnowledgePublish))
        {
            return KnowledgeError.Forbidden("Publishing and retiring articles needs kb.publish.");
        }

        var now = timeProvider.GetUtcNow();
        switch (to, article!.Status)
        {
            case (ArticleStatus.Published, ArticleStatus.Draft or ArticleStatus.InReview or ArticleStatus.Retired):
                article.Publish(person!.Id, now);
                await RecordPublishedRevisionAsync(article, person.Id, now, cancellationToken);
                break;
            case (ArticleStatus.Retired, ArticleStatus.Published):
                article.Retire(person!.Id, now);
                break;
            default:
                return KnowledgeError.Conflict($"A {article.Status} article can't be {(to == ArticleStatus.Published ? "published" : "retired")}.");
        }

        if (await SaveAsync(id, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogTransitioned(logger, id, to);
        return await ToVersionedAsync(article, cancellationToken);
    }

    /// <summary>Loads an article the caller can see, at the If-Match version.</summary>
    private async Task<(Article? Article, CurrentPerson? Person, KnowledgeError? Error)> FindForWriteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var permissions = (await caller.GetAsync(cancellationToken)).Permissions;
        var article = await ArticleAccess.Visible(db.Articles, permissions).SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (article is null)
        {
            return (null, null, KnowledgeError.NotFound);
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return (null, null, KnowledgeError.PreconditionRequired);
        }

        if (!EntityTag.TryParse(ifMatch, out var expected) || expected != article.Version)
        {
            LogConflict(logger, id);
            return (null, null, KnowledgeError.PreconditionFailed);
        }

        if (await currentPerson.GetAsync(cancellationToken) is not { } person)
        {
            return (null, null, KnowledgeError.Forbidden("Only signed-in people can change articles."));
        }

        return (article, person, null);
    }

    private async Task<KnowledgeError?> SaveAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            LogConflict(logger, id);
            return KnowledgeError.PreconditionFailed;
        }
    }

    internal static (string? Title, string? Summary, string? Body) Validate(string? title, string? summary, string? body, Dictionary<string, List<string>> errors)
    {
        var cleanTitle = title?.Trim();
        if (string.IsNullOrEmpty(cleanTitle))
        {
            Add(errors, "title", "A title is required.");
        }
        else if (cleanTitle.Length > Article.TitleMaxLength)
        {
            Add(errors, "title", $"Titles can be at most {Article.TitleMaxLength} characters.");
        }
        else if (cleanTitle.Any(char.IsControl))
        {
            Add(errors, "title", "Titles can't contain control characters or line breaks.");
        }

        var cleanSummary = string.IsNullOrWhiteSpace(summary) ? null : summary.Trim();
        if (cleanSummary is { Length: > Article.SummaryMaxLength })
        {
            Add(errors, "summary", $"Summaries can be at most {Article.SummaryMaxLength} characters.");
        }
        else if (cleanSummary is not null && HasUnsafeControl(cleanSummary))
        {
            Add(errors, "summary", "Summaries can't contain control characters.");
        }

        var cleanBody = body?.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        if (string.IsNullOrEmpty(cleanBody))
        {
            Add(errors, "body", "A body is required.");
        }
        else if (cleanBody.Length > Article.BodyMaxLength)
        {
            Add(errors, "body", $"Bodies can be at most {Article.BodyMaxLength} characters.");
        }
        else if (HasUnsafeControl(cleanBody))
        {
            Add(errors, "body", "Bodies can't contain control characters other than line breaks and tabs.");
        }

        return (cleanTitle, cleanSummary, cleanBody);
    }

    // JSON numbers bind to any enum value, so check it's one we know.
    /// <summary>
    /// The category to store: <paramref name="requested"/> when it's an active value of the knowledge_category list,
    /// <paramref name="current"/> when null (or unchanged, even if since deactivated), none when "".
    /// </summary>
    internal async Task<string?> CategoryAsync(string? requested, string? current, Dictionary<string, List<string>> errors, CancellationToken cancellationToken)
    {
        if (requested is null || requested == current)
        {
            return current;
        }

        if (requested.Length == 0)
        {
            return null;
        }

        var values = await lists.GetValuesAsync(ReservedLists.KnowledgeCategory, cancellationToken) ?? [];
        if (requested.Length > Article.CategoryKeyMaxLength || !values.Any(v => v.IsActive && v.Key == requested))
        {
            Add(errors, "category", "Choose an active value of the knowledge_category list, or \"\" for none.");
        }

        return requested;
    }

    internal static void ValidateAudience(ArticleAudience? audience, Dictionary<string, List<string>> errors)
    {
        if (audience is { } value && !Enum.IsDefined(value))
        {
            Add(errors, "audience", "Audience must be Internal or Public.");
        }
    }

    private static bool HasUnsafeControl(string text) => text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'));

    private static void Add(Dictionary<string, List<string>> errors, string field, string message)
    {
        if (!errors.TryGetValue(field, out var list))
        {
            errors[field] = list = [];
        }

        list.Add(message);
    }

    internal static readonly System.Linq.Expressions.Expression<Func<Article, ArticleRow>> Summary = a =>
        new ArticleRow(a.Id, a.Number, a.Title, a.Summary, a.Audience, a.Status, a.UpdatedAt, a.PublishedAt, a.CategoryKey);

    internal sealed record ArticleRow(Guid Id, long Number, string Title, string? Summary, ArticleAudience Audience, ArticleStatus Status, DateTimeOffset UpdatedAt, DateTimeOffset? PublishedAt, string? CategoryKey)
    {
        public ArticleSummaryDto ToDto() => new(Id, Article.FormatNumber(Number), Title, Summary, Audience, Status, UpdatedAt, PublishedAt, CategoryKey);
    }

    private async Task<VersionedArticle> ToVersionedAsync(Article article, CancellationToken cancellationToken)
    {
        var people = await directory.GetPeopleAsync([article.AuthorId], cancellationToken);
        var author = new ArticlePersonDto(article.AuthorId, people.TryGetValue(article.AuthorId, out var p) ? p.DisplayName : "Unknown person");

        // Pending changes are for writers; readers only ever see the live text.
        Guid? openRevision = ArticleAccess.CanSeeAll((await caller.GetAsync(cancellationToken)).Permissions)
            ? await db.Revisions.AsNoTracking()
                .Where(r => r.ArticleId == article.Id && (r.Status == RevisionStatus.Draft || r.Status == RevisionStatus.InReview))
                .Select(r => (Guid?)r.Id)
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        return new VersionedArticle(
            new ArticleDto(article.Id, Article.FormatNumber(article.Number), article.Title, article.Summary, article.Body, article.Audience, article.Status,
                author, article.CreatedAt, article.UpdatedAt, article.PublishedAt, article.RetiredAt, openRevision, article.CategoryKey),
            article.Version);
    }

    [LoggerMessage(EventId = 10000, Level = LogLevel.Information, Message = "Created knowledge article {ArticleId} ({Audience})")]
    private static partial void LogCreated(ILogger logger, Guid articleId, ArticleAudience audience);

    [LoggerMessage(EventId = 10001, Level = LogLevel.Information, Message = "Updated knowledge article {ArticleId} ({Status}, {Audience})")]
    private static partial void LogUpdated(ILogger logger, Guid articleId, ArticleStatus status, ArticleAudience audience);

    [LoggerMessage(EventId = 10002, Level = LogLevel.Information, Message = "Knowledge article {ArticleId} is now {Status}")]
    private static partial void LogTransitioned(ILogger logger, Guid articleId, ArticleStatus status);

    [LoggerMessage(EventId = 10003, Level = LogLevel.Information, Message = "Deleted draft knowledge article {ArticleId}")]
    private static partial void LogDeleted(ILogger logger, Guid articleId);

    [LoggerMessage(EventId = 10004, Level = LogLevel.Information, Message = "Concurrency conflict on knowledge article {ArticleId}")]
    private static partial void LogConflict(ILogger logger, Guid articleId);
}
