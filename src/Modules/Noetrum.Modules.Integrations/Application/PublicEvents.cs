using System.Text.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Integrations.Domain;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// Turns internal outbox messages into public events. Fields are copied from an explicit allowlist per type, so
/// anything added to an internal payload later stays private until it's added here.
/// </summary>
public static class PublicEvents
{
    private static readonly Dictionary<string, string[]> Fields = new(StringComparer.Ordinal)
    {
        [WorkItemEvents.Created] = ["id", "typeKey", "coreTypeKey"],
        [WorkItemEvents.Updated] = ["id", "typeKey", "changedFields"],
        [WorkItemEvents.StateChanged] = ["id", "typeKey", "fromStatus", "toStatus", "stateCategory"],
        [WorkItemEvents.NoteAdded] = ["id", "typeKey", "noteId", "visibility"],

        // Sent by a CallWebhook action to one webhook (webhookId stays private); the rule appears as automationRule.
        [AutomationEvents.Webhook] = ["id", "typeKey"],
    };

    /// <summary>The single webhook a targeted event goes to, or null when every subscribed webhook gets it.</summary>
    public static Guid? TargetWebhook(OutboxMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.Type != AutomationEvents.Webhook)
        {
            return null;
        }

        // A targeted event that names no readable webhook goes nowhere rather than to every subscriber.
        try
        {
            return JsonNode.Parse(message.Payload)?["webhookId"] is JsonValue v && v.TryGetValue<string>(out var text) && Guid.TryParse(text, out var id)
                ? id
                : Guid.Empty;
        }
        catch (JsonException)
        {
            return Guid.Empty;
        }
    }

    public static IReadOnlyCollection<string> Types => Fields.Keys;

    public static bool IsPublic(string type) => Fields.ContainsKey(type);

    /// <summary>The public form of <paramref name="message"/>, or null when it isn't a public event or can't be read.</summary>
    public static PublishedEvent? From(OutboxMessage message, DateTimeOffset recordedAt)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!Fields.TryGetValue(message.Type, out var allowed))
        {
            return null;
        }

        JsonObject? payload;
        try
        {
            payload = JsonNode.Parse(message.Payload) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        if (payload?["id"] is not JsonValue idValue || !idValue.TryGetValue<string>(out var id) || !Guid.TryParse(id, out var workItemId))
        {
            return null;
        }

        var data = new JsonObject();
        foreach (var field in allowed)
        {
            if (payload[field] is { } value)
            {
                data[field] = value.DeepClone();
            }
        }

        // Lets receivers tell changes made by automation from changes made by people or integrations.
        if (payload["cause"] is JsonObject cause && cause["automationRule"] is JsonValue rule && rule.TryGetValue<string>(out var ruleKey))
        {
            data["automationRule"] = ruleKey;
        }

        return new PublishedEvent(message.Id, message.Type, $"workitems/{workItemId:D}", message.OccurredAt, recordedAt, data);
    }

    /// <summary>The CloudEvents 1.0 structured-mode JSON for an event.</summary>
    public static JsonObject ToCloudEvent(PublishedEvent evt, string source)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return new JsonObject
        {
            ["specversion"] = "1.0",
            ["id"] = evt.Id.ToString("D"),
            ["source"] = source,
            ["type"] = evt.Type,
            ["subject"] = evt.Subject,
            ["time"] = evt.OccurredAt.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            ["datacontenttype"] = "application/json",
            ["data"] = evt.Data.DeepClone(),
        };
    }
}
