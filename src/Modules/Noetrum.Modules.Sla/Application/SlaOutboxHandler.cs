using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.Sla.Data;
using Noetrum.Modules.Sla.Domain;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Sla.Application;

/// <summary>
/// Starts and drives SLA timers from work item events. Creation chooses the policy and starts the timers; status
/// changes and public replies are recorded and the timers replayed from everything recorded, so repeats
/// (at-least-once delivery) and events arriving out of order give the same result. Work on one item is serialized
/// with an advisory lock.
/// </summary>
internal sealed partial class SlaOutboxHandler(
    SlaDbContext db,
    SlaTimerEngine engine,
    IWorkItemReader workItems,
    TimeProvider timeProvider,
    ILogger<SlaOutboxHandler> logger) : IOutboxHandler
{
    private static readonly HashSet<string> Handled = new(StringComparer.Ordinal)
    {
        WorkItemEvents.Created, WorkItemEvents.StateChanged, WorkItemEvents.NoteAdded,
    };

    public bool CanHandle(string eventType) => Handled.Contains(eventType);

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!TryRead(message.Payload, out var payload, out var workItemId))
        {
            LogUnreadable(logger, message.Id, message.Type);
            return;
        }

        db.ChangeTracker.Clear();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await engine.LockAsync(workItemId, cancellationToken);
            var item = await db.Items.AsNoTracking().SingleOrDefaultAsync(i => i.WorkItemId == workItemId, cancellationToken);
            var changed = message.Type switch
            {
                WorkItemEvents.Created => item is null && await StartAsync(message, payload, workItemId, cancellationToken),
                _ when item is { HasSla: false } => false,
                WorkItemEvents.StateChanged => await RecordStateAsync(message, payload, workItemId, cancellationToken),
                _ => await RecordReplyAsync(message, payload, workItemId, cancellationToken),
            };

            if (changed)
            {
                await engine.RecomputeAsync(workItemId, timeProvider.GetUtcNow(), cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>Chooses the policy for a new item and starts its timers. Returns whether anything was stored.</summary>
    private async Task<bool> StartAsync(OutboxMessage message, JsonObject payload, Guid workItemId, CancellationToken cancellationToken)
    {
        if (await workItems.GetAsync(workItemId, cancellationToken) is not { } snapshot)
        {
            LogItemGone(logger, workItemId, message.Id);
            return false;
        }

        // Events recorded before this field existed were always created in a New status.
        var initial = Enum.TryParse<StateCategory>(Text(payload, "stateCategory"), out var category) ? category : StateCategory.New;
        var policy = await engine.SelectPolicyAsync(snapshot, cancellationToken);
        db.Items.Add(new SlaItem(workItemId, snapshot.TypeKey, message.OccurredAt, initial, policy?.Id, policy?.Key, policy?.Name));
        if (policy is null)
        {
            // Nothing to time: forget what was recorded while waiting for this event, and record nothing more.
            await db.SaveChangesAsync(cancellationToken);
            await db.ItemEvents.Where(e => e.WorkItemId == workItemId).ExecuteDeleteAsync(cancellationToken);
            LogNoPolicy(logger, workItemId, snapshot.TypeKey);
            return false;
        }

        var now = timeProvider.GetUtcNow();
        if (policy.ResponseMinutes is { } response)
        {
            db.Timers.Add(new SlaTimer(Guid.CreateVersion7(now), workItemId, SlaTimerKind.Response, TimeSpan.FromMinutes(response), policy.CalendarId, message.OccurredAt));
        }

        if (policy.ResolutionMinutes is { } resolution)
        {
            db.Timers.Add(new SlaTimer(Guid.CreateVersion7(now), workItemId, SlaTimerKind.Resolution, TimeSpan.FromMinutes(resolution), policy.CalendarId, message.OccurredAt));
        }

        // Saved first so the recompute finds the new timers.
        await db.SaveChangesAsync(cancellationToken);
        LogStarted(logger, workItemId, policy.Key, policy.ResponseMinutes, policy.ResolutionMinutes);
        return true;
    }

    private async Task<bool> RecordStateAsync(OutboxMessage message, JsonObject payload, Guid workItemId, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<StateCategory>(Text(payload, "stateCategory"), out var category))
        {
            LogUnreadable(logger, message.Id, message.Type);
            return false;
        }

        return await RecordAsync(new SlaItemEvent(message.Id, workItemId, message.OccurredAt, ClockEventKind.StateChanged, category), cancellationToken);
    }

    /// <summary>Records a public note by someone other than the requester, which meets the response target.</summary>
    private async Task<bool> RecordReplyAsync(OutboxMessage message, JsonObject payload, Guid workItemId, CancellationToken cancellationToken)
    {
        // Automation's notes (no author) and internal notes aren't a response to the requester.
        if (Text(payload, "visibility") != "Public" || ReadGuid(payload["authorId"]) is not { } author)
        {
            return false;
        }

        if (await workItems.GetAsync(workItemId, cancellationToken) is not { } snapshot || snapshot.RequesterId == author)
        {
            return false;
        }

        return await RecordAsync(new SlaItemEvent(message.Id, workItemId, message.OccurredAt, ClockEventKind.Responded, null), cancellationToken);
    }

    /// <summary>Stores the event once (the item lock makes the check and insert safe). Returns whether it was new.</summary>
    private async Task<bool> RecordAsync(SlaItemEvent itemEvent, CancellationToken cancellationToken)
    {
        if (await db.ItemEvents.AnyAsync(e => e.EventId == itemEvent.EventId, cancellationToken))
        {
            return false;
        }

        db.ItemEvents.Add(itemEvent);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static bool TryRead(string json, out JsonObject payload, out Guid workItemId)
    {
        workItemId = Guid.Empty;
        payload = [];
        try
        {
            if (JsonNode.Parse(json) is not JsonObject parsed || ReadGuid(parsed["id"]) is not { } id)
            {
                return false;
            }

            payload = parsed;
            workItemId = id;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? Text(JsonObject payload, string key) => payload[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static Guid? ReadGuid(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out var id) ? id : null;

    [LoggerMessage(EventId = 9030, Level = LogLevel.Information, Message = "Started SLA timers for work item {WorkItemId} under policy {PolicyKey} (response {ResponseMinutes} min, resolution {ResolutionMinutes} min)")]
    private static partial void LogStarted(ILogger logger, Guid workItemId, string policyKey, int? responseMinutes, int? resolutionMinutes);

    [LoggerMessage(EventId = 9031, Level = LogLevel.Debug, Message = "No SLA policy applies to work item {WorkItemId} ({TypeKey})")]
    private static partial void LogNoPolicy(ILogger logger, Guid workItemId, string typeKey);

    [LoggerMessage(EventId = 9032, Level = LogLevel.Warning, Message = "Skipped event {EventId} ({EventType}): its payload couldn't be read")]
    private static partial void LogUnreadable(ILogger logger, Guid eventId, string eventType);

    [LoggerMessage(EventId = 9033, Level = LogLevel.Warning, Message = "Work item {WorkItemId} of event {EventId} no longer exists; no SLA was started")]
    private static partial void LogItemGone(ILogger logger, Guid workItemId, Guid eventId);
}
