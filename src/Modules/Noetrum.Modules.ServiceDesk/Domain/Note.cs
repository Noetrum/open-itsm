using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>Who may read a note.</summary>
/// <remarks>A code vocabulary: new values may be added, so clients should treat unknown values as internal.</remarks>
public enum NoteVisibility
{
    /// <summary>Only people who may read the item's internal notes (<c>workitems.read_internal</c>).</summary>
    Internal = 0,

    /// <summary>Everyone who can read the item, including the requester.</summary>
    Public = 1,
}

/// <summary>
/// A journal entry on a work item. Notes are append-only: they are never edited or deleted, so the journal stays a
/// faithful record of what was said and when.
/// </summary>
[Audited("servicedesk.note")]
public sealed class Note
{
    public const int BodyMaxLength = 32_000;
    public const int RuleKeyMaxLength = 63;

    private Note(Guid id, Guid workItemId, string body, NoteVisibility visibility, Guid? authorId, string? authorRule, DateTimeOffset createdAt)
    {
        Id = id;
        WorkItemId = workItemId;
        Body = body;
        Visibility = visibility;
        AuthorId = authorId;
        AuthorRule = authorRule;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private init; }

    public Guid WorkItemId { get; private init; }

    public string Body { get; private init; }

    public NoteVisibility Visibility { get; private init; }

    /// <summary>The person (or integration's person record) who wrote it; <c>null</c> when automation did.</summary>
    public Guid? AuthorId { get; private init; }

    /// <summary>Key of the automation rule that added the note, when one did.</summary>
    public string? AuthorRule { get; private init; }

    public DateTimeOffset CreatedAt { get; private init; }

    /// <summary>The chat it was a message in, if any.</summary>
    public Guid? ChatId { get; private init; }

    /// <summary>Its place in that chat, from 1 without gaps. Ids can't tell: two messages can be saved in another order than they were made.</summary>
    public int? ChatSequence { get; private init; }

    public static Note ByPerson(Guid id, Guid workItemId, string body, NoteVisibility visibility, Guid authorId, DateTimeOffset now) =>
        new(id, workItemId, body, visibility, authorId, authorRule: null, now);

    public static Note InChat(Guid id, Guid workItemId, string body, Guid authorId, Guid chatId, int sequence, DateTimeOffset now) =>
        new(id, workItemId, body, NoteVisibility.Public, authorId, authorRule: null, now) { ChatId = chatId, ChatSequence = sequence };

    public static Note ByAutomation(Guid id, Guid workItemId, string body, NoteVisibility visibility, string ruleKey, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleKey);
        return new(id, workItemId, body, visibility, authorId: null, ruleKey, now);
    }
}
