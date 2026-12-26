using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.Automation.Data;
using Noetrum.Modules.Automation.Domain;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.SharedKernel.Outbox;
using Npgsql;

namespace Noetrum.Modules.Automation.Application;

/// <param name="ScheduledRuleId">The one rule this message is for.</param>
internal sealed record ScheduledPayload(Guid Id, Guid ScheduledRuleId, string RuleKey);

/// <summary>
/// Runs scheduled rules that are due: finds the work items each rule's filter matches and queues one
/// <see cref="AutomationRule.ScheduledEvent"/> per item through the outbox, where <see cref="AutomationOutboxHandler"/>
/// runs the actions like any other rule (run log, loop guard, retries). A rule acts on an item once, and again only
/// after the item changes, and at most <see cref="AutomationOptions.MaxScheduledItemsPerRun"/> items per turn.
/// </summary>
public sealed partial class ScheduledRuleRunner(
    AutomationDbContext db,
    IWorkItemFinder finder,
    ITypeCatalog types,
    IOptionsMonitor<AutomationOptions> options,
    TimeProvider timeProvider,
    ILogger<ScheduledRuleRunner> logger)
{
    /// <summary>Runs every scheduled rule whose turn has come. Returns how many work items were queued.</summary>
    public async Task<int> RunDueAsync(CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        if (!settings.Enabled)
        {
            return 0;
        }

        var rules = await db.Rules.AsNoTracking()
            .Where(r => r.IsEnabled && r.Triggers.Contains(AutomationRule.ScheduleTrigger) && r.ScheduleEveryMinutes != null && r.ScheduleFilter != null)
            .OrderBy(r => r.Order).ThenBy(r => r.Key)
            .ToListAsync(cancellationToken);
        if (rules.Count == 0)
        {
            return 0;
        }

        var ruleIds = rules.Select(r => r.Id).ToList();
        var states = await db.ScheduleStates.AsNoTracking()
            .Where(s => ruleIds.Contains(s.RuleId))
            .ToDictionaryAsync(s => s.RuleId, cancellationToken);
        var allTypes = await types.ListTypesAsync(cancellationToken);

        var queued = 0;
        foreach (var rule in rules)
        {
            var now = timeProvider.GetUtcNow();
            var state = states.GetValueOrDefault(rule.Id);
            DateTimeOffset? lastRun = state?.LastRunAt;
            var due = lastRun is null || lastRun.Value + TimeSpan.FromMinutes(rule.ScheduleEveryMinutes!.Value) <= now;
            if (!due || !await ClaimAsync(rule.Id, lastRun, now, cancellationToken))
            {
                continue;
            }

            try
            {
                var cursor = state is { CursorUpdatedAt: { } at, CursorId: { } id } ? new WorkItemMatch(id, at) : null;
                queued += await RunAsync(rule, allTypes, settings, cursor, now, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Each rule is its own unit of work: one failing (say, deleted mid-poll) mustn't stop the others.
                db.ChangeTracker.Clear();
                LogRuleFailed(logger, rule.Key, ex);
            }
        }

        return queued;
    }

    /// <summary>
    /// Takes this turn of the rule with a compare-and-set on its last run time, so when several instances poll at
    /// once only one runs it.
    /// </summary>
    private async Task<bool> ClaimAsync(Guid ruleId, DateTimeOffset? lastRun, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (lastRun is { } previous)
        {
            return await db.ScheduleStates
                .Where(s => s.RuleId == ruleId && s.LastRunAt == previous)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastRunAt, now), cancellationToken) == 1;
        }

        db.ScheduleStates.Add(new ScheduleState(ruleId, now));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another instance claimed the rule's first turn.
            db.ChangeTracker.Clear();
            return false;
        }
    }

    private async Task<int> RunAsync(
        AutomationRule rule, IReadOnlyList<TypeSchemaInfo> allTypes, AutomationOptions settings, WorkItemMatch? cursor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var typeKeys = allTypes.Where(t => t.Lineage.Contains(rule.TypeKey, StringComparer.Ordinal)).Select(t => t.Key).ToList();
        IReadOnlyList<WorkItemMatch> matches;
        try
        {
            matches = await finder.FindAsync(typeKeys, rule.ScheduleFilter!.ToJsonString(), settings.MaxScheduledCandidates, onlyId: null, cursor, cancellationToken);
        }
        catch (ArgumentException ex)
        {
            // The filter was valid when saved; a field it uses has since gone. The rule stays inert until fixed.
            LogFilterBroken(logger, rule.Key, ex.Message);
            return 0;
        }

        var ids = matches.Select(m => m.Id).ToList();
        var done = await ActedOnAsync(db, rule, ids, now, cancellationToken);
        var toQueue = matches.Where(m => !AlreadyActedOn(done, m, rule.ScheduleRepeatMinutes, now)).Take(settings.MaxScheduledItemsPerRun).ToList();
        foreach (var match in toQueue)
        {
            db.EnqueueEvent(AutomationRule.ScheduledEvent, new ScheduledPayload(match.Id, rule.Id, rule.Key), now);
        }

        await db.SaveChangesAsync(cancellationToken);

        // Resume after the last item looked at: the last one queued when the per-turn cap cut the turn short (later
        // candidates weren't considered), else the last candidate. Past the end of the matches, start over.
        var next = toQueue.Count >= settings.MaxScheduledItemsPerRun ? toQueue[^1]
            : matches.Count >= settings.MaxScheduledCandidates ? matches[^1]
            : null;
        var ruleId = rule.Id;
        await db.ScheduleStates.Where(s => s.RuleId == ruleId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.CursorUpdatedAt, next == null ? null : next.UpdatedAt).SetProperty(x => x.CursorId, next == null ? null : next.Id), cancellationToken);
        if (next is not null)
        {
            LogContinues(logger, rule.Key);
        }

        LogRan(logger, rule.Key, matches.Count, toQueue.Count);
        return toQueue.Count;
    }

    /// <summary>How long an unfinished run counts as under way; older ones lost their outbox message.</summary>
    internal static readonly TimeSpan StaleRunAfter = TimeSpan.FromHours(6);

    /// <summary>
    /// The rule's latest scheduled run on each of these items (still running?) and when automation started by it last
    /// finished there: its own runs and those of rules reacting to its changes, down the chain.
    /// </summary>
    internal static async Task<Dictionary<Guid, (bool Running, DateTimeOffset? LastFinished)>> ActedOnAsync(
        AutomationDbContext db, AutomationRule rule, IReadOnlyCollection<Guid> workItemIds, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var staleBefore = now - StaleRunAfter;
        var ruleId = rule.Id;
        var ruleKey = rule.Key;
        return (await db.Runs.AsNoTracking()
            .Where(r => workItemIds.Contains(r.WorkItemId)
                && ((r.RuleId == ruleId && r.EventType == AutomationRule.ScheduledEvent) || r.RootRule == ruleKey))
            .GroupBy(r => r.WorkItemId)
            .Select(g => new
            {
                g.Key,
                Running = g.Any(r => r.RuleId == ruleId && r.EventType == AutomationRule.ScheduledEvent && r.FinishedAt == null && r.StartedAt > staleBefore),
                LastFinished = g.Max(r => r.FinishedAt),
            })
            .ToListAsync(cancellationToken))
            .ToDictionary(x => x.Key, x => (x.Running, x.LastFinished));
    }

    /// <summary>
    /// Whether the rule already handled the item as it is now: a run is under way, or one finished after the item's
    /// last change (and, for repeating rules, within the repeat interval). Comparing with the finish time means the
    /// rule's own changes don't make it act again.
    /// </summary>
    internal static bool AlreadyActedOn(
        Dictionary<Guid, (bool Running, DateTimeOffset? LastFinished)> done, WorkItemMatch match, int? repeatMinutes, DateTimeOffset now) =>
        done.TryGetValue(match.Id, out var last)
        && (last.Running
            || (last.LastFinished >= match.UpdatedAt && (repeatMinutes is not { } repeat || last.LastFinished > now - TimeSpan.FromMinutes(repeat))));

    [LoggerMessage(EventId = 5200, Level = LogLevel.Information, Message = "Scheduled automation rule {RuleKey} matched {Matched} work items and queued {Queued}")]
    private static partial void LogRan(ILogger logger, string ruleKey, int matched, int queued);

    [LoggerMessage(EventId = 5201, Level = LogLevel.Warning, Message = "Scheduled automation rule {RuleKey} has a filter that can no longer run: {Error}")]
    private static partial void LogFilterBroken(ILogger logger, string ruleKey, string error);

    [LoggerMessage(EventId = 5203, Level = LogLevel.Error, Message = "Scheduled automation rule {RuleKey} failed this turn")]
    private static partial void LogRuleFailed(ILogger logger, string ruleKey, Exception exception);

    [LoggerMessage(EventId = 5202, Level = LogLevel.Information, Message = "Scheduled automation rule {RuleKey} has more matches to look at; its next turn continues from here")]
    private static partial void LogContinues(ILogger logger, string ruleKey);
}
