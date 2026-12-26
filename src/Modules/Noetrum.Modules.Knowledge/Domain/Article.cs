using System.Text.Json.Serialization;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Knowledge.Domain;

/// <summary>Who may read a published article.</summary>
/// <remarks>A code vocabulary that may gain values; treat values you don't know as the most restrictive.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<ArticleAudience>))]
public enum ArticleAudience
{
    /// <summary>Staff who write knowledge (<c>kb.draft</c>).</summary>
    Internal = 0,

    /// <summary>Everyone with <c>kb.read</c>, including the self-service portal.</summary>
    Public = 1,
}

/// <remarks>A code vocabulary that may gain values (such as a review step); skip states you don't know.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<ArticleStatus>))]
public enum ArticleStatus
{
    Draft = 0,
    Published = 1,
    Retired = 2,
}

/// <summary>A knowledge article: written as a draft, published to its audience, and retired when out of date.</summary>
[Audited("kb.article")]
public sealed class Article
{
    public const int TitleMaxLength = 200;
    public const int SummaryMaxLength = 500;
    public const int BodyMaxLength = 100_000;
    public const string NumberPrefix = "KB";

    public Article(Guid id, string title, string? summary, string body, ArticleAudience audience, Guid authorId, DateTimeOffset createdAt)
    {
        Id = id;
        Title = title;
        Summary = summary;
        Body = body;
        Audience = audience;
        AuthorId = authorId;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
        UpdatedById = authorId;
    }

    public Guid Id { get; private init; }

    /// <summary>Assigned by the database on insert.</summary>
    public long Number { get; private init; }

    public string Title { get; private set; }

    public string? Summary { get; private set; }

    /// <summary>Plain text (Markdown conventions are fine; clients must not render it as HTML).</summary>
    public string Body { get; private set; }

    public ArticleAudience Audience { get; private set; }

    public ArticleStatus Status { get; private set; }

    public Guid AuthorId { get; private init; }

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; }

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; }

    [AuditIgnore]
    public Guid UpdatedById { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    public Guid? PublishedById { get; private set; }

    public DateTimeOffset? RetiredAt { get; private set; }

    [AuditIgnore]
    public uint Version { get; private set; }

    public static string FormatNumber(long number) => $"{NumberPrefix}{number:D6}";

    public void Edit(string title, string? summary, string body, ArticleAudience audience, Guid byId, DateTimeOffset at)
    {
        (Title, Summary, Body, Audience) = (title, summary, body, audience);
        Touch(byId, at);
    }

    /// <summary>Publishes a draft, or restores a retired article.</summary>
    public void Publish(Guid byId, DateTimeOffset at)
    {
        Status = ArticleStatus.Published;
        PublishedAt = at;
        PublishedById = byId;
        RetiredAt = null;
        Touch(byId, at);
    }

    public void Retire(Guid byId, DateTimeOffset at)
    {
        Status = ArticleStatus.Retired;
        RetiredAt = at;
        Touch(byId, at);
    }

    private void Touch(Guid byId, DateTimeOffset at) => (UpdatedById, UpdatedAt) = (byId, at);
}
