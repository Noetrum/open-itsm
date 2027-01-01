using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>How a requester rated the way their work item was handled. An item has at most one; answering again replaces it.</summary>
[Audited("servicedesk.survey_answer")]
public sealed class SurveyAnswer(Guid id, Guid workItemId, Guid personId, int score, string? comment, DateTimeOffset answeredAt)
{
    public const int MinScore = 1;
    public const int MaxScore = 5;
    public const int CommentMaxLength = 2_000;

    public Guid Id { get; private init; } = id;

    public Guid WorkItemId { get; private init; } = workItemId;

    public Guid PersonId { get; private init; } = personId;

    /// <summary>1 (very dissatisfied) to 5 (very satisfied).</summary>
    public int Score { get; private set; } = score;

    public string? Comment { get; private set; } = comment;

    public DateTimeOffset AnsweredAt { get; private set; } = answeredAt;

    public void Change(int score, string? comment, DateTimeOffset now) => (Score, Comment, AnsweredAt) = (score, comment, now);

    /// <summary>
    /// Until when the requester may rate the item; null when they can't: it isn't resolved, isn't something people ask the
    /// service desk for, or they handled it themselves.
    /// </summary>
    public static DateTimeOffset? OpenUntil(WorkItem item, int days)
    {
        ArgumentNullException.ThrowIfNull(item);
        return days > 0
            && item.ResolvedAt is { } resolvedAt
            && item.CoreTypeKey is "incident" or "service_request"
            && item.AssigneeId != item.RequesterId
                ? resolvedAt.AddDays(days)
                : null;
    }
}
