using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Expressions;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Automation.Data;
using Noetrum.Modules.Automation.Domain;
using Noetrum.Modules.Integrations.Contracts;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Automation.Application;

/// <summary>Manages automation rules and their run log. Every definition is validated before it is saved.</summary>
public sealed partial class AutomationRuleService(
    AutomationDbContext db,
    ITypeSchemaService schemas,
    IWebhookTargets webhookTargets,
    IWorkItemFinder finder,
    JsonLogicEvaluator evaluator,
    TimeProvider timeProvider,
    ILogger<AutomationRuleService> logger)
{
    public const int MaxActions = 10;
    public const int MaxAssignments = 20;
    public const int MaxRunPageSize = 100;
    public const int MinScheduleMinutes = 15;
    public const int MaxScheduleMinutes = 10080;
    public const int MaxRepeatMinutes = 43200;

    private static readonly string[] CoreSettablePaths = ["title", "description", "priority"];

    public async Task<IReadOnlyList<AutomationRuleDto>> ListAsync(CancellationToken cancellationToken)
    {
        var rules = await db.Rules.AsNoTracking().OrderBy(r => r.Order).ThenBy(r => r.Key).ToListAsync(cancellationToken);
        return [.. rules.Select(ToDto)];
    }

    public async Task<VersionedAutomationRule?> GetAsync(string key, CancellationToken cancellationToken) =>
        await db.Rules.AsNoTracking().SingleOrDefaultAsync(r => r.Key == key, cancellationToken) is { } rule
            ? new VersionedAutomationRule(ToDto(rule), rule.Version)
            : null;

    public async Task<AutomationResult<VersionedAutomationRule>> CreateAsync(CreateAutomationRuleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Invalid(ValidateKey(request.Key)) is { } badKey)
        {
            return badKey;
        }

        if (await ValidateAsync(Spec.From(request), cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (await db.Rules.AnyAsync(r => r.Key == request.Key, cancellationToken))
        {
            return AutomationError.Conflict("key", $"An automation rule with key '{request.Key}' already exists.");
        }

        var rule = new AutomationRule(OrderedIds.Next(timeProvider.GetUtcNow()), request.Key, request.Name.Trim(), request.TypeKey);
        Spec.From(request).ApplyTo(rule);
        db.Rules.Add(rule);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // A concurrent create with the same key won the unique index.
            if (!await db.Rules.AsNoTracking().AnyAsync(r => r.Key == request.Key, cancellationToken))
            {
                throw;
            }

            return AutomationError.Conflict("key", $"An automation rule with key '{request.Key}' already exists.");
        }

        LogRuleCreated(logger, rule.Key, rule.TypeKey, rule.IsEnabled);
        return (await GetAsync(rule.Key, cancellationToken))!;
    }

    public async Task<AutomationResult<VersionedAutomationRule>> UpdateAsync(string key, UpdateAutomationRuleRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (rule, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var spec = Spec.From(request);
        if (await ValidateAsync(spec, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        spec.ApplyTo(rule!);

        // A changed filter or type matches a different set, so the schedule starts again from the beginning.
        if (await db.ScheduleStates.FindAsync([rule!.Id], cancellationToken) is { } state)
        {
            state.ResetCursor();
        }

        if (await SaveAsync(key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogRuleUpdated(logger, key, rule!.IsEnabled);
        return (await GetAsync(key, cancellationToken))!;
    }

    public async Task<AutomationResult<bool>> DeleteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        var (rule, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        db.Rules.Remove(rule!);
        if (await SaveAsync(key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogRuleDeleted(logger, key);
        return true;
    }

    public async Task<AutomationResult<AutomationRunPage>> ListRunsAsync(string? ruleKey, Guid? workItemId, Guid? before, int? limit, CancellationToken cancellationToken)
    {
        var size = limit ?? 50;
        if (size is < 1 or > MaxRunPageSize)
        {
            return AutomationError.Invalid("limit", $"Limit must be between 1 and {MaxRunPageSize}.");
        }

        var runs = db.Runs.AsNoTracking();
        if (!string.IsNullOrEmpty(ruleKey))
        {
            runs = runs.Where(r => r.RuleKey == ruleKey);
        }

        if (workItemId is { } itemId)
        {
            runs = runs.Where(r => r.WorkItemId == itemId);
        }

        // Ids are UUIDv7, so ordering by id is ordering by start time.
        if (before is { } cursor)
        {
            runs = runs.Where(r => r.Id < cursor);
        }

        var page = await runs.OrderByDescending(r => r.Id).Take(size + 1)
            .Select(r => new AutomationRunDto(r.Id, r.RuleKey, r.MessageId, r.EventType, r.WorkItemId, r.Depth, r.Status, r.CompletedActions, r.Detail, r.StartedAt, r.FinishedAt))
            .ToListAsync(cancellationToken);
        var hasMore = page.Count > size;
        var items = hasMore ? page[..size] : page;
        return new AutomationRunPage(items, hasMore ? items[^1].Id : null);
    }

    /// <summary>Evaluates a saved or draft rule against a sample record. Nothing is changed or logged as a run.</summary>
    internal async Task<AutomationResult<AutomationTestResponse>> TestAsync(AutomationTestRequest request, AutomationEngine engine, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(engine);

        if (request.Record is null)
        {
            return AutomationError.Invalid("record", "Record is required.");
        }

        if (!WorkItemEvents.All.Contains(request.EventType))
        {
            return AutomationError.Invalid("eventType", $"Event type must be one of: {string.Join(", ", WorkItemEvents.All)}.");
        }

        Spec spec;
        if (request.Draft is { } draft)
        {
            spec = Spec.From(draft);
            if (await ValidateAsync(spec, cancellationToken, "draft.") is { } invalid)
            {
                return invalid;
            }
        }
        else if (request.RuleKey is not null && await db.Rules.AsNoTracking().SingleOrDefaultAsync(r => r.Key == request.RuleKey, cancellationToken) is { } saved)
        {
            spec = Spec.From(saved);
        }
        else
        {
            return AutomationError.Invalid("ruleKey", "Send the key of a saved rule, or a draft rule.");
        }

        var automationEvent = new AutomationEvent(request.EventType, Guid.Empty, request.ChangedFields ?? [], request.FromStatus, request.ToStatus, null);
        var context = AutomationEngine.Context(request.Record, automationEvent);
        var requester = request.Record["requesterId"] is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out var parsed) ? parsed : Guid.Empty;

        bool matched;
        try
        {
            matched = engine.Matches(spec.Condition, context);
        }
        catch (JsonLogicException ex)
        {
            return new AutomationTestResponse(false, [], [$"The condition failed: {ex.Message}"]);
        }

        if (!matched)
        {
            return new AutomationTestResponse(false, [], []);
        }

        var planned = new List<PlannedActionDto>();
        var errors = new List<string>();
        foreach (var action in spec.Actions)
        {
            try
            {
                planned.Add(new PlannedActionDto(action.Kind, AutomationEngine.Describe(engine.Plan(action, context, requester))));
            }
            catch (ActionPlanException ex)
            {
                errors.Add(ex.Message);
                break;
            }
        }

        LogTested(logger, request.RuleKey ?? request.Draft?.Key);
        return new AutomationTestResponse(true, planned, errors);
    }

    private async Task<(AutomationRule? Rule, AutomationError? Error)> FindForWriteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        var rule = await db.Rules.SingleOrDefaultAsync(r => r.Key == key, cancellationToken);
        if (rule is null)
        {
            return (null, AutomationError.NotFound($"Automation rule '{key}' does not exist."));
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return (null, AutomationError.PreconditionRequired);
        }

        if (!EntityTag.TryParse(ifMatch, out var expected) || expected != rule.Version)
        {
            LogRuleConflict(logger, key);
            return (null, AutomationError.PreconditionFailed);
        }

        // Loaded at the If-Match version, so the UPDATE/DELETE's "WHERE xmin = ..." catches a concurrent write.
        return (rule, null);
    }

    private async Task<AutomationError?> SaveAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            LogRuleConflict(logger, key);
            return AutomationError.PreconditionFailed;
        }
    }

    private async Task<AutomationError?> ValidateAsync(Spec spec, CancellationToken cancellationToken, string prefix = "")
    {
        var checks = new List<(string Field, string Message)?>
        {
            ValidateText(spec.Name, prefix + "name", 100, required: true),
            ValidateText(spec.Description, prefix + "description", 1000, required: false),
            ValidateCondition(spec.Condition, prefix + "condition"),
        };

        if (spec.Triggers.Contains(AutomationRule.ScheduleTrigger))
        {
            checks.AddRange(ValidateSchedule(spec, prefix));
        }
        else if (spec.Triggers.Count == 0 || spec.Triggers.Any(t => !WorkItemEvents.All.Contains(t)) || spec.Triggers.Distinct(StringComparer.Ordinal).Count() != spec.Triggers.Count)
        {
            checks.Add((prefix + "triggers", $"List one or more of {string.Join(", ", WorkItemEvents.All)}, each once; or schedule alone."));
        }
        else if (spec.Schedule is not null)
        {
            checks.Add((prefix + "schedule", "Only scheduled rules (triggers [\"schedule\"]) take a schedule."));
        }

        if (spec.Actions.Count is 0 or > MaxActions)
        {
            checks.Add((prefix + "actions", $"A rule needs between 1 and {MaxActions} actions."));
        }

        if (Invalid([.. checks]) is { } invalid)
        {
            return invalid;
        }

        if (await ValidateWorkItemTypeAsync(spec.TypeKey, prefix + "typeKey", allowAbstract: true, cancellationToken) is { } badType)
        {
            return Invalid(badType);
        }

        for (var i = 0; i < spec.Actions.Count; i++)
        {
            if (await ValidateActionAsync(spec.Actions[i], $"{prefix}actions[{i}]", cancellationToken) is { } badAction)
            {
                return Invalid(badAction);
            }
        }

        return null;
    }

    /// <summary>
    /// A scheduled rule acts on every item its filter matches, so the filter is its only condition: an in-memory
    /// condition would leave matching items it rejects to be fetched again on every run.
    /// </summary>
    private IEnumerable<(string Field, string Message)?> ValidateSchedule(Spec spec, string prefix)
    {
        if (spec.Triggers.Count != 1)
        {
            yield return (prefix + "triggers", "A scheduled rule has the schedule trigger alone.");
        }

        if (spec.Condition is not null)
        {
            yield return (prefix + "condition", "Scheduled rules choose items with schedule.filter; leave the condition out.");
        }

        if (spec.Schedule is not { } schedule)
        {
            yield return (prefix + "schedule", "Scheduled rules need a schedule: everyMinutes and a filter.");
            yield break;
        }

        if (schedule.EveryMinutes is < MinScheduleMinutes or > MaxScheduleMinutes)
        {
            yield return (prefix + "schedule.everyMinutes", $"Run every {MinScheduleMinutes} to {MaxScheduleMinutes} minutes.");
        }

        if (schedule.RepeatEveryMinutes is { } repeat && (repeat < schedule.EveryMinutes || repeat > MaxRepeatMinutes))
        {
            yield return (prefix + "schedule.repeatEveryMinutes", $"Repeat at most as often as the rule runs ({schedule.EveryMinutes} minutes), and at least every {MaxRepeatMinutes} minutes (30 days); leave it out to act once per change.");
        }

        var filter = schedule.Filter?.ToJsonString();
        if (filter is null)
        {
            yield return (prefix + "schedule.filter", "A filter is required, so a schedule never acts on every item by accident.");
        }
        else if (finder.Validate(filter) is { } error)
        {
            yield return (prefix + "schedule.filter", error);
        }
    }

    private async Task<(string Field, string Message)?> ValidateActionAsync(AutomationActionDto? action, string field, CancellationToken cancellationToken)
    {
        if (action is null || !Enum.IsDefined(action.Kind))
        {
            return (field, "Unknown action kind.");
        }

        var expected = action.Kind switch
        {
            ActionKind.SetFields => new[] { nameof(action.Assignments) },
            ActionKind.Assign => [nameof(action.AssignmentGroupId), nameof(action.AssigneeId)],
            ActionKind.SetStatus => [nameof(action.Status)],
            ActionKind.AddNote => [nameof(action.Body), nameof(action.Visibility)],
            ActionKind.Notify => [nameof(action.Recipients), nameof(action.Message)],
            ActionKind.CallWebhook => [nameof(action.WebhookId)],
            _ => [nameof(action.TypeKey), nameof(action.Title), nameof(action.Description), nameof(action.Priority), nameof(action.AssignmentGroupId), nameof(action.AssigneeId), nameof(action.Ext)],
        };
        var present = new (string Name, bool IsSet)[]
        {
            (nameof(action.Assignments), action.Assignments is not null),
            (nameof(action.AssignmentGroupId), action.AssignmentGroupId is not null),
            (nameof(action.AssigneeId), action.AssigneeId is not null),
            (nameof(action.Status), action.Status is not null),
            (nameof(action.TypeKey), action.TypeKey is not null),
            (nameof(action.Title), action.Title is not null),
            (nameof(action.Description), action.Description is not null),
            (nameof(action.Priority), action.Priority is not null),
            (nameof(action.Ext), action.Ext is not null),
            (nameof(action.Body), action.Body is not null),
            (nameof(action.Visibility), action.Visibility is not null),
            (nameof(action.Recipients), action.Recipients is not null),
            (nameof(action.Message), action.Message is not null),
            (nameof(action.WebhookId), action.WebhookId is not null),
        };
        if (present.FirstOrDefault(p => p.IsSet && !expected.Contains(p.Name)) is { Name: { } extra })
        {
            return (field, $"{action.Kind} actions don't take {Camel(extra)}.");
        }

        if (action.AssigneeId is not null && action.AssignmentGroupId is null)
        {
            return (field, "Set an assignment group when assigning a person.");
        }

        switch (action.Kind)
        {
            case ActionKind.SetFields:
                if (action.Assignments is not { Count: > 0 } assignments || assignments.Count > MaxAssignments)
                {
                    return (field + ".assignments", $"Set between 1 and {MaxAssignments} fields.");
                }

                foreach (var (path, expression) in assignments)
                {
                    var settable = CoreSettablePaths.Contains(path) || (path.StartsWith("ext.", StringComparison.Ordinal) && KeyPattern().IsMatch(path[4..]));
                    if (!settable)
                    {
                        return (field + ".assignments", $"'{path}' can't be set. Use title, description, priority or ext.<field>; status and assignment have their own actions.");
                    }

                    if (ValidateCondition(expression, field + ".assignments") is { } badExpression)
                    {
                        return badExpression;
                    }
                }

                return null;

            case ActionKind.Assign:
                return action.AssignmentGroupId is null ? (field + ".assignmentGroupId", "Assign actions need an assignment group.") : null;

            case ActionKind.SetStatus:
                return string.IsNullOrWhiteSpace(action.Status) || action.Status.Length > 63 ? (field + ".status", "SetStatus actions need a status key.") : null;

            case ActionKind.AddNote:
                if (action.Body is null)
                {
                    return (field + ".body", "AddNote actions need a body.");
                }

                return action.Visibility is "Public" or "Internal"
                    ? ValidateCondition(action.Body, field + ".body")
                    : (field + ".visibility", "Visibility must be Public or Internal.");

            case ActionKind.Notify:
                if (action.Recipients is not { Count: > 0 } recipients || recipients.Any(r => !Enum.IsDefined(r)))
                {
                    return (field + ".recipients", "Choose who to notify: Requester, Assignee and/or AssignmentGroup.");
                }

                return action.Message is null ? (field + ".message", "Notify actions need a message.") : ValidateCondition(action.Message, field + ".message");

            case ActionKind.CallWebhook:
                if (action.WebhookId is not { } webhookId)
                {
                    return (field + ".webhookId", "CallWebhook actions need a webhook.");
                }

                var targets = await webhookTargets.ListAsync(cancellationToken);
                return targets.Any(t => t.Id == webhookId)
                    ? null
                    : (field + ".webhookId", "No such webhook accepts automation calls. Its owner must subscribe it to automation.webhook.");

            default:
                if (await ValidateWorkItemTypeAsync(action.TypeKey, field + ".typeKey", allowAbstract: false, cancellationToken) is { } badType)
                {
                    return badType;
                }

                if (action.Title is null)
                {
                    return (field + ".title", "CreateWorkItem actions need a title.");
                }

                if (action.Priority is { } priority && (priority < 1 || priority > 5))
                {
                    return (field + ".priority", "Priority must be between 1 and 5.");
                }

                return ValidateCondition(action.Title, field + ".title")
                    ?? ValidateCondition(action.Description, field + ".description")
                    ?? (action.Ext ?? []).Select(e => KeyPattern().IsMatch(e.Key) ? ValidateCondition(e.Value, field + ".ext") : (field + ".ext", $"'{e.Key}' is not a valid field key."))
                        .FirstOrDefault(e => e is not null);
        }
    }

    private async Task<(string Field, string Message)?> ValidateWorkItemTypeAsync(string? typeKey, string field, bool allowAbstract, CancellationToken cancellationToken)
    {
        var type = string.IsNullOrWhiteSpace(typeKey) ? null : await schemas.GetTypeAsync(typeKey, cancellationToken);
        if (type is null || type.Family != BaseFamily.WorkItem)
        {
            return (field, $"'{typeKey}' is not a work item type.");
        }

        return !allowAbstract && type.IsAbstract ? (field, $"'{typeKey}' is abstract; choose a concrete type.") : null;
    }

    private (string Field, string Message)? ValidateCondition(JsonNode? expression, string field)
    {
        if (expression is null)
        {
            return null;
        }

        var unknown = evaluator.FindUnknownOperators(expression);
        return unknown.Count == 0 ? null : (field, $"Unknown operators: {string.Join(", ", unknown)}.");
    }

    private static (string Field, string Message)? ValidateKey(string? key) =>
        key is not null && KeyPattern().IsMatch(key) ? null : ("key", "Keys must be 2-63 characters: lowercase letters, digits and underscores, starting with a letter.");

    private static (string Field, string Message)? ValidateText(string? value, string field, int maxLength, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return required ? (field, $"{field} is required.") : null;
        }

        return value.Length > maxLength ? (field, $"{field} must be at most {maxLength} characters.") : null;
    }

    private static AutomationError? Invalid(params (string Field, string Message)?[] checks)
    {
        var errors = checks
            .Where(c => c is not null)
            .GroupBy(c => c!.Value.Field, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(c => c!.Value.Message).ToArray(), StringComparer.Ordinal);
        return errors.Count == 0 ? null : new AutomationError(AutomationErrorKind.Validation, errors);
    }

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    internal static AutomationRuleDto ToDto(AutomationRule rule) => new(
        rule.Key, rule.Name, rule.Description, rule.IsEnabled, rule.TypeKey, [.. rule.Triggers], (JsonObject?)rule.Condition?.DeepClone(),
        AutomationEngine.ReadActions(rule.Actions), rule.Order,
        rule.ScheduleEveryMinutes is { } every && rule.ScheduleFilter is { } filter ? new AutomationScheduleDto(every, (JsonObject)filter.DeepClone(), rule.ScheduleRepeatMinutes) : null);

    /// <summary>The definition shared by create and update requests.</summary>
    private sealed record Spec(
        string Name, string? Description, bool IsEnabled, string TypeKey, IReadOnlyList<string> Triggers, JsonObject? Condition, IReadOnlyList<AutomationActionDto> Actions, int Order,
        AutomationScheduleDto? Schedule)
    {
        public static Spec From(CreateAutomationRuleRequest r) =>
            new(r.Name, NullIfBlank(r.Description), r.IsEnabled, r.TypeKey, r.Triggers ?? [], r.Condition, r.Actions ?? [], r.Order, r.Schedule);

        public static Spec From(UpdateAutomationRuleRequest r) =>
            new(r.Name, NullIfBlank(r.Description), r.IsEnabled, r.TypeKey, r.Triggers ?? [], r.Condition, r.Actions ?? [], r.Order, r.Schedule);

        public static Spec From(AutomationRule r) =>
            new(r.Name, r.Description, r.IsEnabled, r.TypeKey, r.Triggers, r.Condition, AutomationEngine.ReadActions(r.Actions), r.Order, ToDto(r).Schedule);

        public void ApplyTo(AutomationRule rule)
        {
            rule.Name = Name.Trim();
            rule.Description = Description;
            rule.IsEnabled = IsEnabled;
            rule.TypeKey = TypeKey;
            rule.Triggers = [.. Triggers];
            rule.Condition = (JsonObject?)Condition?.DeepClone();
            rule.Actions = AutomationEngine.WriteActions(Actions);
            rule.Order = Order;
            rule.ScheduleEveryMinutes = Schedule?.EveryMinutes;
            rule.ScheduleRepeatMinutes = Schedule?.RepeatEveryMinutes;
            rule.ScheduleFilter = (JsonObject?)Schedule?.Filter?.DeepClone();
        }

        private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{1,62}$")]
    private static partial Regex KeyPattern();

    [LoggerMessage(EventId = 5000, Level = LogLevel.Information, Message = "Created automation rule {RuleKey} for type {TypeKey} (enabled: {Enabled})")]
    private static partial void LogRuleCreated(ILogger logger, string ruleKey, string typeKey, bool enabled);

    [LoggerMessage(EventId = 5001, Level = LogLevel.Information, Message = "Updated automation rule {RuleKey} (enabled: {Enabled})")]
    private static partial void LogRuleUpdated(ILogger logger, string ruleKey, bool enabled);

    [LoggerMessage(EventId = 5002, Level = LogLevel.Information, Message = "Deleted automation rule {RuleKey}")]
    private static partial void LogRuleDeleted(ILogger logger, string ruleKey);

    [LoggerMessage(EventId = 5003, Level = LogLevel.Information, Message = "Concurrency conflict on automation rule {RuleKey}")]
    private static partial void LogRuleConflict(ILogger logger, string ruleKey);

    [LoggerMessage(EventId = 5004, Level = LogLevel.Debug, Message = "Tested automation rule {RuleKey}")]
    private static partial void LogTested(ILogger logger, string? ruleKey);
}
