using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.EmailIntake.Data;
using Noetrum.Modules.EmailIntake.Domain;

namespace Noetrum.Modules.EmailIntake.Api;

/// <param name="Sender">The sender's address (lowercase), when the message had a usable one.</param>
/// <param name="PersonId">The person the sender was matched to, if any.</param>
/// <param name="Reason">Why it was ignored, rejected or failed.</param>
/// <param name="WorkItemId">The item raised or replied to.</param>
public sealed record IntakeMessageDto(
    Guid Id,
    string MailboxKey,
    string? Sender,
    Guid? PersonId,
    string Subject,
    IntakeOutcome Outcome,
    string? Reason,
    Guid? WorkItemId,
    DateTimeOffset ReceivedAt,
    DateTimeOffset ProcessedAt);

public sealed record IntakeMessagePage(IReadOnlyList<IntakeMessageDto> Items, Guid? NextBefore);

/// <summary>The processing log of email intake, so administrators can see why a message did or didn't become a ticket.</summary>
internal static partial class EmailIntakeEndpoints
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    /// <summary>Newest first. Pass <c>nextBefore</c> from the previous page as <c>before</c> to continue.</summary>
    public static async Task<Results<Ok<IntakeMessagePage>, ValidationProblem>> List(
        EmailIntakeDbContext db,
        string? mailbox,
        IntakeOutcome? outcome,
        Guid? before,
        int? limit,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var take = limit ?? DefaultLimit;
        if (take is < 1 or > MaxLimit)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["limit"] = [$"limit must be between 1 and {MaxLimit}."] });
        }

        var query = db.Messages.AsNoTracking();
        if (!string.IsNullOrEmpty(mailbox))
        {
            query = query.Where(m => m.MailboxKey == mailbox);
        }

        if (outcome is { } kind)
        {
            query = query.Where(m => m.Outcome == kind);
        }

        // Ids are time-ordered, so the primary key pages newest first.
        if (before is { } cursor)
        {
            query = query.Where(m => m.Id < cursor);
        }

        var page = await query
            .OrderByDescending(m => m.Id)
            .Take(take + 1)
            .Select(m => new IntakeMessageDto(m.Id, m.MailboxKey, m.Sender, m.PersonId, m.Subject, m.Outcome, m.Reason, m.WorkItemId, m.ReceivedAt, m.ProcessedAt))
            .ToListAsync(cancellationToken);
        var items = page.Take(take).ToList();
        var logger = loggers.CreateLogger(typeof(EmailIntakeEndpoints));
        LogListed(logger, items.Count);
        return TypedResults.Ok(new IntakeMessagePage(items, page.Count > take ? items[^1].Id : null));
    }

    [LoggerMessage(EventId = 11200, Level = LogLevel.Debug, Message = "Listed {Count} email intake log entries")]
    private static partial void LogListed(ILogger logger, int count);
}
