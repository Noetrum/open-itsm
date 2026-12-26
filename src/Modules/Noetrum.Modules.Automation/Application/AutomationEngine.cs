using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Noetrum.Expressions;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Automation.Domain;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Automation.Application;

/// <summary>A work item event as automation reads it from the outbox.</summary>
internal sealed record AutomationEvent(string Type, Guid WorkItemId, IReadOnlyList<string> ChangedFields, string? FromStatus, string? ToStatus, EventCause? Cause)
{
    public static bool TryParse(OutboxMessage message, out AutomationEvent automationEvent)
    {
        automationEvent = null!;
        JsonObject? payload;
        try
        {
            payload = JsonNode.Parse(message.Payload) as JsonObject;
        }
        catch (JsonException)
        {
            return false;
        }

        if (payload?["id"] is not JsonValue idValue || !idValue.TryGetValue<string>(out var idText) || !Guid.TryParse(idText, out var id))
        {
            return false;
        }

        var changed = payload["changedFields"] is JsonArray fields
            ? fields.Select(f => f is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToList()
            : [];
        EventCause? cause = null;
        if (payload["cause"] is JsonObject c && c["automationRule"] is JsonValue rule && rule.TryGetValue<string>(out var ruleKey)
            && c["depth"] is JsonValue depthValue && depthValue.TryGetValue<int>(out var depth))
        {
            cause = new EventCause(ruleKey, depth, c["rootRule"] is JsonValue root && root.TryGetValue<string>(out var rootRule) ? rootRule : null);
        }

        automationEvent = new AutomationEvent(message.Type, id, changed, Text(payload, "fromStatus"), Text(payload, "toStatus"), cause);
        return true;
    }

    private static string? Text(JsonObject payload, string key) => payload[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}

/// <summary>What one action would do: patch the triggering item, create another, add a note, notify or call a webhook.</summary>
internal sealed record PlannedAction(
    ActionKind Kind,
    JsonObject? Patch,
    AutomationWorkItemRequest? Create,
    PlannedNote? Note = null,
    PlannedNotify? Notify = null,
    Guid? WebhookId = null);

internal sealed record PlannedNote(string Body, string Visibility);

internal sealed record PlannedNotify(IReadOnlyList<NotifyRecipient> Recipients, string Message);

/// <summary>Thrown when an action's expressions can't produce a usable value. The run fails with the message.</summary>
public sealed class ActionPlanException : Exception
{
    public ActionPlanException()
    {
    }

    public ActionPlanException(string message)
        : base(message)
    {
    }

    public ActionPlanException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Evaluates rule conditions and turns actions into concrete changes. Pure: it changes nothing itself.</summary>
internal sealed class AutomationEngine(JsonLogicEvaluator evaluator)
{
    public static readonly JsonSerializerOptions ActionJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static IReadOnlyList<AutomationActionDto> ReadActions(JsonNode actions) =>
        actions.Deserialize<List<AutomationActionDto>>(ActionJson) ?? [];

    public static JsonNode WriteActions(IReadOnlyList<AutomationActionDto> actions) =>
        JsonSerializer.SerializeToNode(actions, ActionJson) ?? new JsonArray();

    /// <summary>The data conditions and expressions see: the record, plus the event under <c>event</c>.</summary>
    public static JsonObject Context(JsonObject record, AutomationEvent automationEvent)
    {
        var context = (JsonObject)record.DeepClone();
        context["event"] = new JsonObject
        {
            ["type"] = automationEvent.Type,
            ["changedFields"] = new JsonArray([.. automationEvent.ChangedFields.Select(f => (JsonNode?)JsonValue.Create(f))]),
            ["fromStatus"] = automationEvent.FromStatus,
            ["toStatus"] = automationEvent.ToStatus,
        };
        return context;
    }

    /// <summary>Whether the condition holds; a missing condition always does. Throws <see cref="JsonLogicException"/>.</summary>
    public bool Matches(JsonObject? condition, JsonObject context) =>
        condition is null || evaluator.IsTruthy(condition, new EvaluationContext(context));

    public PlannedAction Plan(AutomationActionDto action, JsonObject context, Guid requesterId)
    {
        ArgumentNullException.ThrowIfNull(action);
        switch (action.Kind)
        {
            case ActionKind.SetFields:
                var patch = new JsonObject();
                foreach (var (path, expression) in action.Assignments ?? [])
                {
                    var value = Evaluate(expression, context, path);
                    if (path.StartsWith("ext.", StringComparison.Ordinal))
                    {
                        var ext = patch["ext"] as JsonObject ?? [];
                        ext[path[4..]] = value;
                        patch["ext"] = ext;
                    }
                    else
                    {
                        patch[path] = value;
                    }
                }

                return new PlannedAction(action.Kind, patch, null);

            case ActionKind.Assign:
                return new PlannedAction(action.Kind, new JsonObject
                {
                    ["assignmentGroupId"] = action.AssignmentGroupId?.ToString(),
                    ["assigneeId"] = action.AssigneeId?.ToString(),
                }, null);

            case ActionKind.SetStatus:
                return new PlannedAction(action.Kind, new JsonObject { ["status"] = action.Status }, null);

            case ActionKind.CreateWorkItem:
                var title = Evaluate(action.Title, context, "title") is JsonValue t && t.TryGetValue<string>(out var titleText) && !string.IsNullOrWhiteSpace(titleText)
                    ? titleText
                    : throw new ActionPlanException("The new work item's title must evaluate to non-empty text.");
                string? description = null;
                if (action.Description is not null)
                {
                    description = Evaluate(action.Description, context, "description") switch
                    {
                        null => null,
                        JsonValue d when d.TryGetValue<string>(out var text) => text,
                        _ => throw new ActionPlanException("The new work item's description must evaluate to text."),
                    };
                }

                var newExt = new JsonObject();
                foreach (var (key, expression) in action.Ext ?? [])
                {
                    newExt[key] = Evaluate(expression, context, $"ext.{key}");
                }

                return new PlannedAction(action.Kind, null, new AutomationWorkItemRequest(
                    action.TypeKey ?? string.Empty, title, requesterId, description, action.Priority, action.AssignmentGroupId, action.AssigneeId, newExt));

            case ActionKind.AddNote:
                return new PlannedAction(action.Kind, null, null,
                    Note: new PlannedNote(EvaluateText(action.Body, context, "body"), action.Visibility ?? string.Empty));

            case ActionKind.Notify:
                return new PlannedAction(action.Kind, null, null,
                    Notify: new PlannedNotify([.. (action.Recipients ?? []).Distinct()], EvaluateText(action.Message, context, "message")));

            case ActionKind.CallWebhook:
                return new PlannedAction(action.Kind, null, null,
                    WebhookId: action.WebhookId ?? throw new ActionPlanException("CallWebhook actions need a webhook."));

            default:
                throw new ActionPlanException($"Action kind {action.Kind} is not supported.");
        }
    }

    /// <summary>The effect of a planned action, for dry runs.</summary>
    public static JsonObject Describe(PlannedAction planned)
    {
        ArgumentNullException.ThrowIfNull(planned);
        object? effect = planned switch
        {
            { Patch: { } patch } => patch,
            { Create: { } create } => create,
            { Note: { } note } => note,
            { Notify: { } notify } => notify,
            { WebhookId: { } webhookId } => new { webhookId },
            _ => null,
        };
        return effect is JsonObject json ? json.DeepClone().AsObject() : JsonSerializer.SerializeToNode(effect, ActionJson)?.AsObject() ?? [];
    }

    /// <summary>Evaluates an expression that must produce non-blank text.</summary>
    private string EvaluateText(JsonNode? expression, JsonObject context, string target) =>
        Evaluate(expression, context, target) is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text)
            ? text.Trim()
            : throw new ActionPlanException($"The {target} must evaluate to non-empty text.");

    private JsonNode? Evaluate(JsonNode? expression, JsonObject context, string target)
    {
        try
        {
            return evaluator.Evaluate(expression, new EvaluationContext(context))?.DeepClone();
        }
        catch (JsonLogicException ex)
        {
            throw new ActionPlanException($"The expression for '{target}' failed: {ex.Message}");
        }
    }
}
