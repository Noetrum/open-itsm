using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Expressions;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Automation.Data;
using Noetrum.Modules.Automation.Domain;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Automation.Application;

/// <summary>
/// Runs automation rules for work item events from the outbox. Each matching rule gets a run in the log; its
/// actions execute in order as the rule, and the changes they make carry the rule as their cause, one step
/// deeper. A rule never reacts to its own change, and chains deeper than <see cref="AutomationOptions.MaxChainDepth"/>
/// are stopped, so rules can't loop.
/// </summary>
internal sealed partial class AutomationOutboxHandler(
    AutomationDbContext db,
    IWorkItemAutomation workItems,
    IWorkItemFinder finder,
    ITypeSchemaService schemas,
    AutomationEngine engine,
    IOptionsMonitor<AutomationOptions> options,
    TimeProvider timeProvider,
    ILogger<AutomationOutboxHandler> logger) : IOutboxHandler
{
    public bool CanHandle(string eventType) => WorkItemEvents.All.Contains(eventType) || eventType == AutomationRule.ScheduledEvent;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        // The outbox reuses one scope per batch; a failed save must not leave queued events or run changes for the next message.
        db.ChangeTracker.Clear();
        var settings = options.CurrentValue;
        if (!settings.Enabled)
        {
            LogDisabled(logger, message.Id);
            return;
        }

        // A malformed payload would fail the same way on every retry, so it is logged and dropped.
        if (!AutomationEvent.TryParse(message, out var automationEvent))
        {
            LogMalformed(logger, message.Id, message.Type);
            return;
        }

        var scheduled = message.Type == AutomationRule.ScheduledEvent;
        var rules = scheduled
            ? await ScheduledRulesAsync(message, cancellationToken)
            : await db.Rules.AsNoTracking()
                .Where(r => r.IsEnabled && r.Triggers.Contains(message.Type))
                .OrderBy(r => r.Order).ThenBy(r => r.Key)
                .ToListAsync(cancellationToken);
        if (rules.Count == 0)
        {
            return;
        }

        var item = await workItems.GetAsync(automationEvent.WorkItemId, cancellationToken);
        if (item is null)
        {
            LogItemGone(logger, automationEvent.WorkItemId, message.Id);
            return;
        }

        var lineage = (await schemas.GetTypeAsync(item.TypeKey, cancellationToken))?.Lineage ?? [item.TypeKey];
        var depth = (automationEvent.Cause?.Depth ?? 0) + 1;
        var runs = await db.Runs.Where(r => r.MessageId == message.Id).ToDictionaryAsync(r => r.RuleId, cancellationToken);

        foreach (var rule in rules.Where(r => lineage.Contains(r.TypeKey, StringComparer.Ordinal)))
        {
            if (runs.TryGetValue(rule.Id, out var run) && run.IsFinished)
            {
                continue;
            }

            if (run is null)
            {
                run = scheduled
                    ? await StartScheduledRunAsync(rule, message, automationEvent, item, depth, settings.MaxChainDepth, cancellationToken)
                    : await StartRunAsync(rule, message, automationEvent, item, depth, settings.MaxChainDepth, cancellationToken);
                if (run is null || run.IsFinished)
                {
                    continue;
                }
            }

            item = await ExecuteAsync(rule, run, automationEvent, item, cancellationToken);
            if (item is null)
            {
                return;
            }
        }
    }

    /// <summary>The rule a scheduled message is for, if it's still an enabled scheduled rule.</summary>
    private async Task<List<AutomationRule>> ScheduledRulesAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        if (JsonNode.Parse(message.Payload)?["scheduledRuleId"] is not JsonValue value || !value.TryGetValue<string>(out var text) || !Guid.TryParse(text, out var ruleId))
        {
            LogMalformed(logger, message.Id, message.Type);
            return [];
        }

        return await db.Rules.AsNoTracking()
            .Where(r => r.Id == ruleId && r.IsEnabled && r.Triggers.Contains(AutomationRule.ScheduleTrigger) && r.ScheduleFilter != null)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Namespace of the module's advisory locks, so they never collide with another module's.</summary>
    private const int LockSpace = 0x415554;

    /// <summary>
    /// Starts a scheduled rule's run on the item if it's still due. Two deliveries for the same rule and item (a turn
    /// queued again while the outbox was backed up, handled by two instances at once) would both find it due before
    /// either recorded its run, so the check and the start hold an advisory lock on the pair; the loser skips, and
    /// the recorded run then makes later deliveries skip too.
    /// </summary>
    private async Task<AutomationRun?> StartScheduledRunAsync(
        AutomationRule rule, OutboxMessage message, AutomationEvent automationEvent, WorkItemSnapshot item, int depth, int maxDepth, CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
        {
            return await StillDueAsync(rule, item, cancellationToken)
                ? await StartRunAsync(rule, message, automationEvent, item, depth, maxDepth, cancellationToken)
                : null;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // One lock per (rule, work item), hashed by Postgres so every instance agrees; a collision only makes an
        // unrelated pair wait for the rule's next turn.
        var key = $"{rule.Id:N}:{item.Id:N}";
        if (!await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({LockSpace}, hashtext({key})) AS \"Value\"").SingleAsync(cancellationToken))
        {
            LogScheduleSkipped(logger, rule.Key, item.Id, "another delivery for the same item is starting the rule");
            return null;
        }

        if (!await StillDueAsync(rule, item, cancellationToken))
        {
            return null;
        }

        var run = await StartRunAsync(rule, message, automationEvent, item, depth, maxDepth, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return run;
    }

    /// <summary>
    /// Whether a scheduled rule should still act on the item: it may have changed since it was queued, and a backed-up
    /// outbox can deliver a second message for the same item before the first one's run is recorded.
    /// </summary>
    private async Task<bool> StillDueAsync(AutomationRule rule, WorkItemSnapshot item, CancellationToken cancellationToken)
    {
        IReadOnlyList<WorkItemMatch> matches;
        try
        {
            matches = await finder.FindAsync([item.TypeKey], rule.ScheduleFilter!.ToJsonString(), 1, item.Id, after: null, cancellationToken);
        }
        catch (ArgumentException ex)
        {
            LogScheduleSkipped(logger, rule.Key, item.Id, ex.Message);
            return false;
        }

        if (matches is not [var match])
        {
            LogScheduleSkipped(logger, rule.Key, item.Id, "it no longer matches the filter");
            return false;
        }

        var now = timeProvider.GetUtcNow();
        var done = await ScheduledRuleRunner.ActedOnAsync(db, rule, [item.Id], now, cancellationToken);
        if (ScheduledRuleRunner.AlreadyActedOn(done, match, rule.ScheduleRepeatMinutes, now))
        {
            LogScheduleSkipped(logger, rule.Key, item.Id, "the rule already acted on it since it last changed");
            return false;
        }

        return true;
    }

    /// <summary>Checks the loop guard and the condition; returns the new run, or <c>null</c> when the rule doesn't apply.</summary>
    private async Task<AutomationRun?> StartRunAsync(
        AutomationRule rule, OutboxMessage message, AutomationEvent automationEvent, WorkItemSnapshot item, int depth, int maxDepth, CancellationToken cancellationToken)
    {
        // A rule reacting to its own change would loop; this is expected and not worth a log entry per change.
        if (automationEvent.Cause?.AutomationRule == rule.Key)
        {
            LogOwnChange(logger, rule.Key, message.Id);
            return null;
        }

        var run = new AutomationRun(NewRunId(timeProvider.GetUtcNow()), rule.Id, rule.Key, message.Id, message.Type, item.Id, depth, timeProvider.GetUtcNow())
        {
            RootRule = automationEvent.Cause is { } cause ? cause.RootRule ?? cause.AutomationRule : rule.Key,
        };
        bool matched;
        try
        {
            matched = engine.Matches(rule.Condition, AutomationEngine.Context(item.Record, automationEvent));
        }
        catch (JsonLogicException ex)
        {
            // Fail closed: a condition that can't be evaluated never runs its actions.
            run.Finish(RunStatus.Failed, $"The condition failed: {ex.Message}", timeProvider.GetUtcNow());
            await SaveRunAsync(run, cancellationToken);
            LogConditionFailed(logger, rule.Key, item.Id, ex.Message);
            return run;
        }

        if (!matched)
        {
            LogNotMatched(logger, rule.Key, item.Id);
            return null;
        }

        if (depth > maxDepth)
        {
            run.Finish(RunStatus.Skipped, $"Stopped by the loop guard: this would be automation step {depth}, and at most {maxDepth} may follow one another (triggered by rule '{automationEvent.Cause?.AutomationRule}').", timeProvider.GetUtcNow());
            await SaveRunAsync(run, cancellationToken);
            LogLoopGuard(logger, rule.Key, item.Id, depth, maxDepth);
            return run;
        }

        await SaveRunAsync(run, cancellationToken);
        LogMatched(logger, rule.Key, item.Id, message.Type, depth);
        return run;
    }

    /// <summary>Runs the rule's remaining actions. Returns the item's latest state, or <c>null</c> if it disappeared.</summary>
    private async Task<WorkItemSnapshot?> ExecuteAsync(AutomationRule rule, AutomationRun run, AutomationEvent automationEvent, WorkItemSnapshot item, CancellationToken cancellationToken)
    {
        var actions = AutomationEngine.ReadActions(rule.Actions);
        var cause = new EventCause(rule.Key, run.Depth, run.RootRule ?? rule.Key);
        for (var i = run.CompletedActions; i < actions.Count; i++)
        {
            PlannedAction planned;
            try
            {
                planned = engine.Plan(actions[i], AutomationEngine.Context(item.Record, automationEvent), item.RequesterId);
            }
            catch (ActionPlanException ex)
            {
                await FailAsync(run, rule, item, i, ex.Message, cancellationToken);
                return item;
            }

            var result = planned switch
            {
                { Patch: { } patch } => await workItems.UpdateAsync(item.Id, patch, cause, cancellationToken),
                { Create: { } create } => await workItems.CreateAsync(create, cause, cancellationToken),
                { Note: { } note } => await workItems.AddNoteAsync(item.Id, ActionId(run.Id, i), note.Body, note.Visibility, cause, cancellationToken),
                { Notify: { } notify } => Enqueue(item, AutomationEvents.Notify,
                    new AutomationEvents.NotifyPayload(item.Id, item.TypeKey, notify.Recipients, notify.Message, rule.Name, cause)),
                { WebhookId: { } webhookId } => Enqueue(item, AutomationEvents.Webhook,
                    new AutomationEvents.WebhookPayload(item.Id, item.TypeKey, webhookId, cause)),
                _ => throw new InvalidOperationException($"Action {i + 1} of rule '{rule.Key}' planned nothing."),
            };

            if (result.IsConflict)
            {
                // Someone changed the item at the same moment. The outbox redelivers the message; this run resumes here.
                LogConflict(logger, rule.Key, item.Id, i);
                throw new AutomationRetryException($"Work item {item.Id} changed while automation rule '{rule.Key}' was updating it.");
            }

            if (!result.Succeeded)
            {
                await FailAsync(run, rule, item, i, string.Join(" ", result.Errors), cancellationToken);
                return item;
            }

            // Queued requests (Notify, CallWebhook) are saved here with the progress, so each is sent exactly once.
            run.ActionCompleted(planned.Create is null ? null : $"Action {i + 1} created work item {result.WorkItemId}.");
            await db.SaveChangesAsync(cancellationToken);
            if (planned.Patch is null && planned.Create is null)
            {
                // Notes, notifications and webhook calls leave the item as it was.
                continue;
            }

            var latest = await workItems.GetAsync(item.Id, cancellationToken);
            if (latest is null)
            {
                run.Finish(RunStatus.Failed, "The work item was deleted while the rule ran.", timeProvider.GetUtcNow());
                await db.SaveChangesAsync(cancellationToken);
                return null;
            }

            item = latest;
        }

        run.Finish(RunStatus.Succeeded, null, timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        LogSucceeded(logger, rule.Key, item.Id, actions.Count);
        return item;
    }

    /// <summary>
    /// A new run's id, with the ids after it reserved for its actions. Without the reservation, runs started while ids
    /// are consecutive (after the clock went back) would share action ids.
    /// </summary>
    internal static Guid NewRunId(DateTimeOffset at) => OrderedIds.Reserve(at, 1 + AutomationRuleService.MaxActions);

    /// <summary>The id for action <paramref name="index"/> of a run: the same on every retry, and in the actions' order.</summary>
    internal static Guid ActionId(Guid runId, int index) => OrderedIds.Offset(runId, 1 + index);

    private WorkItemCommandResult Enqueue(WorkItemSnapshot item, string type, object payload)
    {
        db.EnqueueEvent(type, payload, timeProvider.GetUtcNow());
        return new WorkItemCommandResult(item.Id, []);
    }

    private async Task FailAsync(AutomationRun run, AutomationRule rule, WorkItemSnapshot item, int index, string reason, CancellationToken cancellationToken)
    {
        run.Finish(RunStatus.Failed, $"Action {index + 1} failed: {reason}", timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        LogActionFailed(logger, rule.Key, item.Id, index + 1, reason);
    }

    private async Task SaveRunAsync(AutomationRun run, CancellationToken cancellationToken)
    {
        db.Runs.Add(run);
        await db.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(EventId = 5100, Level = LogLevel.Debug, Message = "Automation is disabled; ignoring outbox message {MessageId}")]
    private static partial void LogDisabled(ILogger logger, Guid messageId);

    [LoggerMessage(EventId = 5101, Level = LogLevel.Warning, Message = "Outbox message {MessageId} ({EventType}) has no usable work item id; automation skipped it")]
    private static partial void LogMalformed(ILogger logger, Guid messageId, string eventType);

    [LoggerMessage(EventId = 5102, Level = LogLevel.Debug, Message = "Work item {WorkItemId} from outbox message {MessageId} no longer exists")]
    private static partial void LogItemGone(ILogger logger, Guid workItemId, Guid messageId);

    [LoggerMessage(EventId = 5103, Level = LogLevel.Debug, Message = "Automation rule {RuleKey} ignores its own change (message {MessageId})")]
    private static partial void LogOwnChange(ILogger logger, string ruleKey, Guid messageId);

    [LoggerMessage(EventId = 5104, Level = LogLevel.Warning, Message = "Condition of automation rule {RuleKey} failed for work item {WorkItemId}: {Error}")]
    private static partial void LogConditionFailed(ILogger logger, string ruleKey, Guid workItemId, string error);

    [LoggerMessage(EventId = 5105, Level = LogLevel.Debug, Message = "Automation rule {RuleKey} doesn't match work item {WorkItemId}")]
    private static partial void LogNotMatched(ILogger logger, string ruleKey, Guid workItemId);

    [LoggerMessage(EventId = 5106, Level = LogLevel.Warning, Message = "Loop guard stopped automation rule {RuleKey} on work item {WorkItemId} at step {Depth} (max {MaxDepth})")]
    private static partial void LogLoopGuard(ILogger logger, string ruleKey, Guid workItemId, int depth, int maxDepth);

    [LoggerMessage(EventId = 5107, Level = LogLevel.Information, Message = "Automation rule {RuleKey} matched work item {WorkItemId} on {EventType} (step {Depth})")]
    private static partial void LogMatched(ILogger logger, string ruleKey, Guid workItemId, string eventType, int depth);

    [LoggerMessage(EventId = 5108, Level = LogLevel.Information, Message = "Automation rule {RuleKey} hit a concurrent change on work item {WorkItemId} at action {Index}; will retry")]
    private static partial void LogConflict(ILogger logger, string ruleKey, Guid workItemId, int index);

    [LoggerMessage(EventId = 5109, Level = LogLevel.Warning, Message = "Automation rule {RuleKey} failed on work item {WorkItemId} at action {ActionNumber}: {Reason}")]
    private static partial void LogActionFailed(ILogger logger, string ruleKey, Guid workItemId, int actionNumber, string reason);

    [LoggerMessage(EventId = 5111, Level = LogLevel.Debug, Message = "Scheduled automation rule {RuleKey} skipped work item {WorkItemId}: {Reason}")]
    private static partial void LogScheduleSkipped(ILogger logger, string ruleKey, Guid workItemId, string reason);

    [LoggerMessage(EventId = 5110, Level = LogLevel.Information, Message = "Automation rule {RuleKey} completed {Count} actions on work item {WorkItemId}")]
    private static partial void LogSucceeded(ILogger logger, string ruleKey, Guid workItemId, int count);
}

/// <summary>Signals the outbox to redeliver the message later (a transient conflict, not a failure of the rule).</summary>
public sealed class AutomationRetryException : Exception
{
    public AutomationRetryException()
    {
    }

    public AutomationRetryException(string message)
        : base(message)
    {
    }

    public AutomationRetryException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
