using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Knowledge.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.Knowledge.Application;

/// <summary>
/// Revisions: changes to a published article are written as a revision (draft, then in review) while readers keep
/// seeing the live text, and a knowledge manager publishes it. Only writers (<c>kb.draft</c> or <c>kb.publish</c>)
/// see revisions. A draft revision belongs to its author; once in review only knowledge managers change it.
/// </summary>
public sealed partial class ArticleService
{
    public const int MaxRevisionsListed = 100;

    public async Task<KnowledgeResult<IReadOnlyList<ArticleRevisionSummaryDto>>> ListRevisionsAsync(Guid articleId, CancellationToken cancellationToken)
    {
        if (!await WriterCanSeeAsync(articleId, cancellationToken))
        {
            return KnowledgeError.NotFound;
        }

        var revisions = await db.Revisions.AsNoTracking()
            .Where(r => r.ArticleId == articleId)
            .OrderByDescending(r => r.Number)
            .Take(MaxRevisionsListed)
            .Select(r => new { r.Id, r.Number, r.Title, r.Status, r.AuthorId, r.UpdatedAt, r.PublishedAt })
            .ToListAsync(cancellationToken);
        var people = await directory.GetPeopleAsync([.. revisions.Select(r => r.AuthorId).Distinct()], cancellationToken);
        return new KnowledgeResult<IReadOnlyList<ArticleRevisionSummaryDto>>(
            [.. revisions.Select(r => new ArticleRevisionSummaryDto(r.Id, r.Number, r.Title, r.Status, Person(people, r.AuthorId), r.UpdatedAt, r.PublishedAt))],
            null);
    }

    public async Task<KnowledgeResult<VersionedRevision>> GetRevisionAsync(Guid articleId, Guid revisionId, CancellationToken cancellationToken)
    {
        if (!await WriterCanSeeAsync(articleId, cancellationToken))
        {
            return KnowledgeError.NotFound;
        }

        var revision = await db.Revisions.AsNoTracking().SingleOrDefaultAsync(r => r.Id == revisionId && r.ArticleId == articleId, cancellationToken);
        return revision is null ? KnowledgeError.RevisionNotFound : await ToVersionedAsync(revision, cancellationToken);
    }

    /// <summary>Starts a revision of a published article from its live text. The endpoint requires <c>kb.draft</c>.</summary>
    public async Task<KnowledgeResult<VersionedRevision>> StartRevisionAsync(Guid articleId, CancellationToken cancellationToken)
    {
        if (!ArticleAccess.CanSeeAll((await caller.GetAsync(cancellationToken)).Permissions))
        {
            return KnowledgeError.NotFound;
        }

        var article = await db.Articles.AsNoTracking().SingleOrDefaultAsync(a => a.Id == articleId, cancellationToken);
        if (article is null)
        {
            return KnowledgeError.NotFound;
        }

        if (article.Status != ArticleStatus.Published)
        {
            return KnowledgeError.Conflict($"Revisions are for published articles; edit a {article.Status} article directly.");
        }

        if (await currentPerson.GetAsync(cancellationToken) is not { } person)
        {
            return KnowledgeError.Forbidden("Only signed-in people can change articles.");
        }

        if (await OpenRevisionAsync(articleId, cancellationToken) is { } open)
        {
            return OpenRevisionConflict(open);
        }

        var now = timeProvider.GetUtcNow();
        var revision = new ArticleRevision(OrderedIds.Next(now), articleId, await NextRevisionNumberAsync(articleId, cancellationToken),
            article.Title, article.Summary, article.Body, article.Audience, person.Id, now, article.CategoryKey);
        db.Revisions.Add(revision);
        if (await SaveRevisionAsync(articleId, cancellationToken) is { } error)
        {
            return await OpenRevisionAsync(articleId, cancellationToken) is { } raced ? OpenRevisionConflict(raced) : error;
        }

        LogRevisionStarted(logger, articleId, revision.Number);
        return await ToVersionedAsync(revision, cancellationToken);
    }

    public async Task<KnowledgeResult<VersionedRevision>> UpdateRevisionAsync(
        Guid articleId, Guid revisionId, UpdateArticleRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (revision, person, error) = await FindRevisionForWriteAsync(articleId, revisionId, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (await CannotChangeAsync(revision!, person!.Id, cancellationToken) is { } denied)
        {
            return denied;
        }

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var (title, summary, body) = Validate(request.Title, request.Summary, request.Body, errors);
        ValidateAudience(request.Audience, errors);
        var category = await CategoryAsync(request.Category, revision!.CategoryKey, errors, cancellationToken);
        if (errors.Count > 0)
        {
            return KnowledgeError.Invalid(errors);
        }

        revision.Edit(title!, summary, body!, request.Audience ?? revision.Audience, category, timeProvider.GetUtcNow());
        return await SaveAndReturnAsync(revision, cancellationToken);
    }

    /// <summary>Sends a draft revision for review. Its author or a knowledge manager can.</summary>
    public async Task<KnowledgeResult<VersionedRevision>> SubmitRevisionAsync(Guid articleId, Guid revisionId, string? ifMatch, CancellationToken cancellationToken)
    {
        var (revision, person, error) = await FindRevisionForWriteAsync(articleId, revisionId, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (revision!.Status != RevisionStatus.Draft)
        {
            return KnowledgeError.Conflict($"Only draft revisions can be submitted for review; this one is {revision.Status}.");
        }

        if (await CannotChangeAsync(revision, person!.Id, cancellationToken) is { } denied)
        {
            return denied;
        }

        revision.SetReview(inReview: true, timeProvider.GetUtcNow());
        return await SaveAndReturnAsync(revision, cancellationToken);
    }

    /// <summary>Returns a revision in review to draft. The endpoint requires <c>kb.publish</c>.</summary>
    public async Task<KnowledgeResult<VersionedRevision>> ReturnRevisionAsync(Guid articleId, Guid revisionId, string? ifMatch, CancellationToken cancellationToken)
    {
        var (revision, _, error) = await FindRevisionForWriteAsync(articleId, revisionId, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (revision!.Status != RevisionStatus.InReview)
        {
            return KnowledgeError.Conflict($"Only revisions in review can be returned to draft; this one is {revision.Status}.");
        }

        revision.SetReview(inReview: false, timeProvider.GetUtcNow());
        return await SaveAndReturnAsync(revision, cancellationToken);
    }

    /// <summary>Puts an open revision live (knowledge managers may skip review). The endpoint requires <c>kb.publish</c>.</summary>
    public async Task<KnowledgeResult<VersionedArticle>> PublishRevisionAsync(Guid articleId, Guid revisionId, string? ifMatch, CancellationToken cancellationToken)
    {
        var (revision, person, error) = await FindRevisionForWriteAsync(articleId, revisionId, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (!revision!.IsOpen)
        {
            return KnowledgeError.Conflict("This revision was already published.");
        }

        var article = await db.Articles.SingleAsync(a => a.Id == articleId, cancellationToken);
        if (article.Status != ArticleStatus.Published)
        {
            return KnowledgeError.Conflict($"The article is {article.Status}; restore it before publishing changes.");
        }

        var now = timeProvider.GetUtcNow();
        article.Apply(revision, person!.Id, now);
        revision.MarkPublished(person.Id, now);
        if (await SaveRevisionAsync(articleId, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogRevisionPublished(logger, articleId, revision.Number);
        return await ToVersionedAsync(article, cancellationToken);
    }

    /// <summary>Discards an open revision. Its author or a knowledge manager can (only managers once it's in review).</summary>
    public async Task<KnowledgeResult<bool>> DiscardRevisionAsync(Guid articleId, Guid revisionId, string? ifMatch, CancellationToken cancellationToken)
    {
        var (revision, person, error) = await FindRevisionForWriteAsync(articleId, revisionId, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (!revision!.IsOpen)
        {
            return KnowledgeError.Conflict("Published revisions are the article's history and can't be discarded.");
        }

        if (await CannotChangeAsync(revision, person!.Id, cancellationToken) is { } denied)
        {
            return denied;
        }

        db.Revisions.Remove(revision);
        if (await SaveRevisionAsync(articleId, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogRevisionDiscarded(logger, articleId, revision.Number);
        return true;
    }

    /// <summary>Adds a published revision holding the article's live text, for its history. Saved with the caller's changes.</summary>
    private async Task RecordPublishedRevisionAsync(Article article, Guid byId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var revision = new ArticleRevision(OrderedIds.Next(at), article.Id, await NextRevisionNumberAsync(article.Id, cancellationToken),
            article.Title, article.Summary, article.Body, article.Audience, byId, at, article.CategoryKey);
        revision.MarkPublished(byId, at);
        db.Revisions.Add(revision);
    }

    private async Task<int> NextRevisionNumberAsync(Guid articleId, CancellationToken cancellationToken) =>
        (await db.Revisions.Where(r => r.ArticleId == articleId).MaxAsync(r => (int?)r.Number, cancellationToken) ?? 0) + 1;

    private Task<ArticleRevision?> OpenRevisionAsync(Guid articleId, CancellationToken cancellationToken) =>
        db.Revisions.AsNoTracking().SingleOrDefaultAsync(r => r.ArticleId == articleId && (r.Status == RevisionStatus.Draft || r.Status == RevisionStatus.InReview), cancellationToken);

    private static KnowledgeError OpenRevisionConflict(ArticleRevision open) =>
        KnowledgeError.Conflict($"This article already has open changes (revision {open.Number}, id {open.Id}). Continue that one, or discard it first.");

    private async Task<bool> WriterCanSeeAsync(Guid articleId, CancellationToken cancellationToken) =>
        ArticleAccess.CanSeeAll((await caller.GetAsync(cancellationToken)).Permissions)
        && await db.Articles.AnyAsync(a => a.Id == articleId, cancellationToken);

    /// <summary>A draft revision is its author's (or a knowledge manager's) to change; in review, only managers'.</summary>
    private async Task<KnowledgeError?> CannotChangeAsync(ArticleRevision revision, Guid personId, CancellationToken cancellationToken)
    {
        var permissions = (await caller.GetAsync(cancellationToken)).Permissions;
        if (permissions.Has(CorePermissions.KnowledgePublish))
        {
            return null;
        }

        if (revision.Status != RevisionStatus.Draft)
        {
            return KnowledgeError.Forbidden("Only knowledge managers (kb.publish) can change a revision in review.");
        }

        return permissions.Has(CorePermissions.KnowledgeDraft) && revision.AuthorId == personId
            ? null
            : KnowledgeError.Forbidden("Only the revision's author or a knowledge manager (kb.publish) can change it.");
    }

    private async Task<(ArticleRevision? Revision, CurrentPerson? Person, KnowledgeError? Error)> FindRevisionForWriteAsync(
        Guid articleId, Guid revisionId, string? ifMatch, CancellationToken cancellationToken)
    {
        if (!await WriterCanSeeAsync(articleId, cancellationToken))
        {
            return (null, null, KnowledgeError.NotFound);
        }

        var revision = await db.Revisions.SingleOrDefaultAsync(r => r.Id == revisionId && r.ArticleId == articleId, cancellationToken);
        if (revision is null)
        {
            return (null, null, KnowledgeError.RevisionNotFound);
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return (null, null, KnowledgeError.PreconditionRequired);
        }

        if (!EntityTag.TryParse(ifMatch, out var expected) || expected != revision.Version)
        {
            LogConflict(logger, articleId);
            return (null, null, KnowledgeError.PreconditionFailed);
        }

        return await currentPerson.GetAsync(cancellationToken) is { } person
            ? (revision, person, null)
            : (null, null, KnowledgeError.Forbidden("Only signed-in people can change articles."));
    }

    private async Task<KnowledgeResult<VersionedRevision>> SaveAndReturnAsync(ArticleRevision revision, CancellationToken cancellationToken)
    {
        if (await SaveRevisionAsync(revision.ArticleId, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogRevisionChanged(logger, revision.ArticleId, revision.Number, revision.Status);
        return await ToVersionedAsync(revision, cancellationToken);
    }

    private async Task<KnowledgeError?> SaveRevisionAsync(Guid articleId, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            LogConflict(logger, articleId);
            return KnowledgeError.PreconditionFailed;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another revision was started or numbered at the same moment.
            db.ChangeTracker.Clear();
            LogConflict(logger, articleId);
            return KnowledgeError.Conflict("Someone else changed this article's revisions at the same time. Reload and try again.");
        }
    }

    private async Task<VersionedRevision> ToVersionedAsync(ArticleRevision revision, CancellationToken cancellationToken)
    {
        var people = await directory.GetPeopleAsync([revision.AuthorId], cancellationToken);
        return new VersionedRevision(
            new ArticleRevisionDto(revision.Id, revision.ArticleId, revision.Number, revision.Title, revision.Summary, revision.Body, revision.Audience,
                revision.Status, Person(people, revision.AuthorId), revision.CreatedAt, revision.UpdatedAt, revision.PublishedAt, revision.CategoryKey),
            revision.Version);
    }

    private static ArticlePersonDto Person(IReadOnlyDictionary<Guid, PersonInfo> people, Guid id) =>
        new(id, people.TryGetValue(id, out var p) ? p.DisplayName : "Unknown person");

    [LoggerMessage(EventId = 10010, Level = LogLevel.Information, Message = "Started revision {Number} of knowledge article {ArticleId}")]
    private static partial void LogRevisionStarted(ILogger logger, Guid articleId, int number);

    [LoggerMessage(EventId = 10011, Level = LogLevel.Information, Message = "Revision {Number} of knowledge article {ArticleId} is now {Status}")]
    private static partial void LogRevisionChanged(ILogger logger, Guid articleId, int number, RevisionStatus status);

    [LoggerMessage(EventId = 10012, Level = LogLevel.Information, Message = "Published revision {Number} of knowledge article {ArticleId}")]
    private static partial void LogRevisionPublished(ILogger logger, Guid articleId, int number);

    [LoggerMessage(EventId = 10013, Level = LogLevel.Information, Message = "Discarded revision {Number} of knowledge article {ArticleId}")]
    private static partial void LogRevisionDiscarded(ILogger logger, Guid articleId, int number);
}
