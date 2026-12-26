using Noetrum.Modules.Knowledge.Domain;

namespace Noetrum.Modules.Knowledge.Application;

public sealed record ArticlePersonDto(Guid Id, string DisplayName);

/// <param name="OpenRevisionId">For writers: the revision with pending changes to this published article, if any.</param>
public sealed record ArticleDto(
    Guid Id,
    string Number,
    string Title,
    string? Summary,
    string Body,
    ArticleAudience Audience,
    ArticleStatus Status,
    ArticlePersonDto Author,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? RetiredAt,
    Guid? OpenRevisionId);

/// <summary>An article in a list: everything but the body.</summary>
public sealed record ArticleSummaryDto(
    Guid Id,
    string Number,
    string Title,
    string? Summary,
    ArticleAudience Audience,
    ArticleStatus Status,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? PublishedAt);

/// <summary>A work item an article is linked to.</summary>
/// <param name="StateCategory"><c>New</c>, <c>Active</c>, <c>Pending</c>, <c>Resolved</c> or <c>Closed</c>; may gain values.</param>
public sealed record ArticleWorkItemDto(Guid Id, string Number, string TypeKey, string Title, string Status, string StateCategory);

/// <param name="NextBefore">Pass as <c>before</c> for the next page; <c>null</c> on the last page and for searches.</param>
public sealed record ArticlePage(IReadOnlyList<ArticleSummaryDto> Items, Guid? NextBefore);

/// <param name="Audience">Defaults to Internal, so nothing reaches the portal by accident.</param>
public sealed record CreateArticleRequest(string? Title, string? Summary, string? Body, ArticleAudience? Audience);

public sealed record UpdateArticleRequest(string? Title, string? Summary, string? Body, ArticleAudience? Audience);

/// <param name="Status">Only articles in this state.</param>
/// <param name="Q">Words to find in the title, summary and body (web search syntax). Results are ordered by relevance.</param>
public sealed record ArticleQuery(ArticleStatus? Status, ArticleAudience? Audience, string? Q, Guid? Before, int? Limit);

public sealed record VersionedArticle(ArticleDto Article, uint Version);

/// <summary>A version of an article's text: pending changes (Draft, InReview) or history (Published).</summary>
public sealed record ArticleRevisionDto(
    Guid Id,
    Guid ArticleId,
    int Number,
    string Title,
    string? Summary,
    string Body,
    ArticleAudience Audience,
    RevisionStatus Status,
    ArticlePersonDto Author,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? PublishedAt);

/// <summary>A revision in a list: everything but the text.</summary>
public sealed record ArticleRevisionSummaryDto(Guid Id, int Number, string Title, RevisionStatus Status, ArticlePersonDto Author, DateTimeOffset UpdatedAt, DateTimeOffset? PublishedAt);

public sealed record VersionedRevision(ArticleRevisionDto Revision, uint Version);

public enum KnowledgeErrorKind
{
    Validation,
    NotFound,
    Forbidden,
    Conflict,
    PreconditionRequired,
    PreconditionFailed,
}

public sealed record KnowledgeError(KnowledgeErrorKind Kind, IReadOnlyDictionary<string, string[]> Errors)
{
    public static KnowledgeError PreconditionRequired { get; } = Of(KnowledgeErrorKind.PreconditionRequired, "Send the current ETag in If-Match.");

    public static KnowledgeError PreconditionFailed { get; } = Of(KnowledgeErrorKind.PreconditionFailed, "It changed since you read it. Reload it and try again.");

    public static KnowledgeError NotFound { get; } = Of(KnowledgeErrorKind.NotFound, "Article not found.");

    public static KnowledgeError RevisionNotFound { get; } = Of(KnowledgeErrorKind.NotFound, "Revision not found.");

    public static KnowledgeError WorkItemNotFound { get; } = Of(KnowledgeErrorKind.NotFound, "Work item not found.");

    public static KnowledgeError Forbidden(string message) => Of(KnowledgeErrorKind.Forbidden, message);

    public static KnowledgeError Conflict(string message) => Of(KnowledgeErrorKind.Conflict, message);

    public static KnowledgeError Invalid(Dictionary<string, List<string>> errors) =>
        new(KnowledgeErrorKind.Validation, errors.ToDictionary(e => e.Key, e => e.Value.ToArray(), StringComparer.Ordinal));

    public static KnowledgeError Invalid(string field, string message) => new(KnowledgeErrorKind.Validation, new Dictionary<string, string[]> { [field] = [message] });

    private static KnowledgeError Of(KnowledgeErrorKind kind, string message) => new(kind, new Dictionary<string, string[]> { [string.Empty] = [message] });
}

public sealed record KnowledgeResult<T>(T? Value, KnowledgeError? Error)
{
    public static implicit operator KnowledgeResult<T>(KnowledgeError error) => new(default, error);

    public static implicit operator KnowledgeResult<T>(T value) => new(value, null);
}
