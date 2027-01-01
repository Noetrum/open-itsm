using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Modules.Settings.Contracts;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Satisfaction surveys of resolved incidents and requests. Only the requester can answer, for as many days as the
/// <see cref="ServiceDeskSettings.SurveyDays"/> setting says. The answer is shown to them and to those with
/// <c>workitems.read_internal</c> on the item, not to others who can open it.
/// </summary>
public sealed partial class SurveyService(
    ServiceDeskDbContext db,
    WorkItemService workItems,
    ICurrentCaller currentCaller,
    ISystemSettings settings,
    TimeProvider timeProvider,
    ILogger<SurveyService> logger) : IWorkItemSurveys
{
    public const int MaxListed = 50;

    public async Task<WorkItemResult<SurveyDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await workItems.GetActorAsync(cancellationToken);
        return await ReadAsync(actor, id, cancellationToken) is { } item ? await ToDtoAsync(actor, item, cancellationToken) : WorkItemError.NotFound;
    }

    public async Task<WorkItemResult<SurveyDto>> AnswerAsync(Guid id, AnswerSurveyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = await workItems.GetActorAsync(cancellationToken);
        if (await ReadAsync(actor, id, cancellationToken) is not { } item)
        {
            return WorkItemError.NotFound;
        }

        if (actor.PersonId is not { } me || item.RequesterId != me)
        {
            LogDenied(logger, id);
            return WorkItemError.Forbidden("Only the requester can rate how a work item was handled.");
        }

        if (request.Score is < SurveyAnswer.MinScore or > SurveyAnswer.MaxScore)
        {
            return WorkItemError.Invalid("score", $"Choose a score from {SurveyAnswer.MinScore} to {SurveyAnswer.MaxScore}.");
        }

        var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        if (comment?.Length > SurveyAnswer.CommentMaxLength)
        {
            return WorkItemError.Invalid("comment", $"A comment can have at most {SurveyAnswer.CommentMaxLength} characters.");
        }

        if (comment?.Contains('\0', StringComparison.Ordinal) == true)
        {
            return WorkItemError.Invalid("comment", "A comment can't contain null characters.");
        }

        var now = timeProvider.GetUtcNow();
        if (await OpenUntilAsync(item, cancellationToken) is not { } until || until <= now)
        {
            return WorkItemError.Conflict("This work item can't be rated now. It can be for a while after it's resolved.");
        }

        if (await db.SurveyAnswers.SingleOrDefaultAsync(a => a.WorkItemId == id, cancellationToken) is { } existing)
        {
            existing.Change(request.Score, comment, now);
        }
        else
        {
            db.SurveyAnswers.Add(new SurveyAnswer(OrderedIds.Next(now), id, me, request.Score, comment, now));
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return WorkItemError.Conflict("You answered this at the same moment somewhere else. Check your answer and try again.");
        }

        LogAnswered(logger, id, request.Score);
        return await ToDtoAsync(actor, item, cancellationToken);
    }

    /// <summary>The newest answers in the period, on items the caller may report on and read internal notes of.</summary>
    public async Task<WorkItemResult<IReadOnlyList<SurveyResultDto>>> ListAsync(string? coreType, int? days, int? maxScore, CancellationToken cancellationToken)
    {
        var window = days ?? 30;
        if (window is < 1 or > WorkItemReportService.MaxDays)
        {
            return WorkItemError.Invalid("days", $"Days must be between 1 and {WorkItemReportService.MaxDays}.");
        }

        var highest = maxScore ?? SurveyAnswer.MaxScore;
        if (highest is < SurveyAnswer.MinScore or > SurveyAnswer.MaxScore)
        {
            return WorkItemError.Invalid("maxScore", $"The highest score must be from {SurveyAnswer.MinScore} to {SurveyAnswer.MaxScore}.");
        }

        var actor = await workItems.GetActorAsync(cancellationToken);
        var items = db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.ReportsRead))
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsReadInternal));
        if (!string.IsNullOrWhiteSpace(coreType))
        {
            items = items.Where(w => w.CoreTypeKey == coreType);
        }

        // The same days as the work item report.
        var zone = (await currentCaller.GetAsync(cancellationToken)).TimeZone;
        var since = LocalDays.StartOf(LocalDays.DayOf(timeProvider.GetUtcNow(), zone).AddDays(1 - window), zone);
        var found = await db.SurveyAnswers.AsNoTracking()
            .Where(a => a.AnsweredAt >= since && a.Score <= highest)
            .Join(items, a => a.WorkItemId, w => w.Id, (a, w) => new { Answer = a, w.CoreTypeKey, w.Number, w.Title })
            .OrderByDescending(x => x.Answer.AnsweredAt).ThenByDescending(x => x.Answer.Id)
            .Take(MaxListed)
            .ToListAsync(cancellationToken);
        return found
            .Select(x => new SurveyResultDto(x.Answer.WorkItemId, WorkItem.FormatNumber(x.CoreTypeKey, x.Number), x.Title, x.Answer.Score, x.Answer.Comment, x.Answer.AnsweredAt))
            .ToList();
    }

    public async Task<bool> IsWaitingAsync(Guid workItemId, CancellationToken cancellationToken) =>
        await db.WorkItems.AsNoTracking().SingleOrDefaultAsync(w => w.Id == workItemId, cancellationToken) is { } item
        && await OpenUntilAsync(item, cancellationToken) is { } until && until > timeProvider.GetUtcNow()
        && !await db.SurveyAnswers.AnyAsync(a => a.WorkItemId == workItemId, cancellationToken);

    private async Task<DateTimeOffset?> OpenUntilAsync(WorkItem item, CancellationToken cancellationToken) =>
        SurveyAnswer.OpenUntil(item, await settings.GetAsync(ServiceDeskSettings.SurveyDays, cancellationToken));

    private async Task<WorkItem?> ReadAsync(Actor actor, Guid id, CancellationToken cancellationToken) =>
        await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken);

    private async Task<SurveyDto> ToDtoAsync(Actor actor, WorkItem item, CancellationToken cancellationToken)
    {
        var isRequester = actor.PersonId == item.RequesterId;
        var until = isRequester ? await OpenUntilAsync(item, cancellationToken) : null;
        var canAnswer = until > timeProvider.GetUtcNow();
        var answer = isRequester || WorkItemAccess.Allows(actor, CorePermissions.WorkItemsReadInternal, item)
            ? await db.SurveyAnswers.AsNoTracking()
                .Where(a => a.WorkItemId == item.Id)
                .Select(a => new SurveyAnswerDto(a.Score, a.Comment, a.AnsweredAt))
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        return new SurveyDto(canAnswer, canAnswer ? until : null, answer);
    }

    [LoggerMessage(EventId = 4220, Level = LogLevel.Information, Message = "Work item {WorkItemId} was rated {Score} by its requester")]
    private static partial void LogAnswered(ILogger logger, Guid workItemId, int score);

    [LoggerMessage(EventId = 4221, Level = LogLevel.Warning, Message = "Denied a rating of work item {WorkItemId} by someone other than its requester")]
    private static partial void LogDenied(ILogger logger, Guid workItemId);
}
