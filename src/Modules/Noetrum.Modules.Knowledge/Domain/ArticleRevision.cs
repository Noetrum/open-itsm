using System.Text.Json.Serialization;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Knowledge.Domain;

/// <remarks>A code vocabulary that may gain values; skip states you don't know.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<RevisionStatus>))]
public enum RevisionStatus
{
    /// <summary>Being written; readers still see the live article.</summary>
    Draft = 0,

    /// <summary>Submitted for a knowledge manager to publish or return.</summary>
    InReview = 1,

    /// <summary>Went live; kept as the article's history.</summary>
    Published = 2,
}

/// <summary>
/// A numbered version of an article's text. Changes to a published article are written as an open revision (draft or
/// in review) while readers keep seeing the live text; publishing it puts it live. Every publish leaves a published
/// revision, so they form the article's history. An article has at most one open revision.
/// </summary>
[Audited("kb.article_revision")]
public sealed class ArticleRevision
{
    public ArticleRevision(Guid id, Guid articleId, int number, string title, string? summary, string body, ArticleAudience audience, Guid authorId, DateTimeOffset createdAt, string? categoryKey = null)
    {
        CategoryKey = categoryKey;
        Id = id;
        ArticleId = articleId;
        Number = number;
        Title = title;
        Summary = summary;
        Body = body;
        Audience = audience;
        AuthorId = authorId;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private init; }

    public Guid ArticleId { get; private init; }

    /// <summary>1, 2, 3... per article.</summary>
    public int Number { get; private init; }

    public string Title { get; private set; }

    public string? Summary { get; private set; }

    public string Body { get; private set; }

    public ArticleAudience Audience { get; private set; }

    public string? CategoryKey { get; private set; }

    public RevisionStatus Status { get; private set; }

    public Guid AuthorId { get; private init; }

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; }

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    public Guid? PublishedById { get; private set; }

    [AuditIgnore]
    public ulong Version { get; private set; }

    public bool IsOpen => Status is RevisionStatus.Draft or RevisionStatus.InReview;

    public void Edit(string title, string? summary, string body, ArticleAudience audience, string? categoryKey, DateTimeOffset at) =>
        (Title, Summary, Body, Audience, CategoryKey, UpdatedAt) = (title, summary, body, audience, categoryKey, at);

    public void SetReview(bool inReview, DateTimeOffset at) =>
        (Status, UpdatedAt) = (inReview ? RevisionStatus.InReview : RevisionStatus.Draft, at);

    public void MarkPublished(Guid byId, DateTimeOffset at) =>
        (Status, PublishedAt, PublishedById, UpdatedAt) = (RevisionStatus.Published, at, byId, at);
}
