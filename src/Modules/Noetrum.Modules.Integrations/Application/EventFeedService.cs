using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Integrations.Data;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// The pull alternative to webhooks: events in order, read with a cursor. Events only appear once they've
/// settled (see <see cref="EventFeedOptions.SettleDelay"/>) so a cursor never skips one that committed late.
/// </summary>
public sealed class EventFeedService(
    IntegrationsDbContext db,
    IOptionsMonitor<IntegrationsOptions> options,
    ICurrentCaller currentCaller,
    TimeProvider timeProvider,
    ILogger<EventFeedService> logger)
{
    public const int DefaultLimit = 100;
    public const int MaxLimit = 500;

    public async Task<IntegrationsResult<EventPage>> ReadAsync(long? after, int? limit, string? types, CancellationToken cancellationToken)
    {
        if (after is < 0)
        {
            return IntegrationsError.Invalid("after", "The cursor can't be negative. Start from 0.");
        }

        if (limit is < 1 or > MaxLimit)
        {
            return IntegrationsError.Invalid("limit", $"Limit must be 1-{MaxLimit}.");
        }

        var wanted = (types ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();
        if (wanted.Any(t => !PublicEvents.IsPublic(t)))
        {
            return IntegrationsError.Invalid("types", $"Event types are: {string.Join(", ", PublicEvents.Types.Order(StringComparer.Ordinal))}.");
        }

        // Automation calls are recorded only so their deliveries have an event; they're meant for one webhook, not the feed.
        // Types needing more than events.read (ci.* needs cmdb.read) are left out for callers without it.
        var caller = await currentCaller.GetAsync(cancellationToken);
        var readable = PublicEvents.Types.Where(t => t != AutomationEvents.Webhook && PublicEvents.MayReceive(t, caller.Permissions.Permissions)).ToList();
        if (wanted.FirstOrDefault(t => !readable.Contains(t)) is { } hidden)
        {
            return IntegrationsError.Forbidden($"Reading {hidden} events needs {PublicEvents.RequiredPermission(hidden) ?? CorePermissions.EventsRead}.");
        }

        var settings = options.CurrentValue.Events;
        var cursor = after ?? 0;
        var take = limit ?? DefaultLimit;
        var settled = timeProvider.GetUtcNow() - settings.SettleDelay;
        var shown = wanted.Count > 0 ? wanted : readable;
        var query = db.Events.AsNoTracking().Where(e => e.Sequence > cursor && e.RecordedAt <= settled && shown.Contains(e.Type));

        var events = await query.OrderBy(e => e.Sequence).Take(take + 1).ToListAsync(cancellationToken);
        var page = events.Take(take).ToList();
        Log.EventFeedRead(logger, cursor, page.Count);
        return new EventPage(
            [.. page.Select(e => new CloudEventDto("1.0", e.Id.ToString("D"), settings.Source, e.Type, e.Subject, e.OccurredAt, "application/json", e.Data))],
            page.Count > 0 ? page[^1].Sequence : cursor,
            events.Count > take);
    }
}
