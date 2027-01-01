using System.Text.Json;
using System.Text.Json.Nodes;
using Noetrum.Authorization;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Cmdb.Contracts;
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
    private const string WorkItems = "workitems";

    private static readonly Dictionary<string, EventSpec> Specs = new(StringComparer.Ordinal)
    {
        [WorkItemEvents.Created] = new(["id", "typeKey", "coreTypeKey"], WorkItems),
        [WorkItemEvents.Updated] = new(["id", "typeKey", "changedFields"], WorkItems),
        [WorkItemEvents.StateChanged] = new(["id", "typeKey", "fromStatus", "toStatus", "stateCategory"], WorkItems),
        [WorkItemEvents.NoteAdded] = new(["id", "typeKey", "noteId", "visibility", "chatId"], WorkItems),

        [WorkItemEvents.AttachmentAdded] = new(["id", "typeKey", "attachmentId", "visibility"], WorkItems),

        // Approver and requester ids stay private; receivers read them through the approvals API with their own permissions.
        [WorkItemEvents.ApprovalRequested] = new(["id", "typeKey", "approvalId", "status", "stage"], WorkItems),
        [WorkItemEvents.ApprovalDecided] = new(["id", "typeKey", "approvalId", "status", "stage"], WorkItems),
        [WorkItemEvents.ApprovalCompleted] = new(["id", "typeKey", "approvalId", "status", "stage"], WorkItems),

        // Sent by a CallWebhook action to one webhook (webhookId stays private); the rule appears as automationRule.
        [AutomationEvents.Webhook] = new(["id", "typeKey"], WorkItems),

        // events.read covers work item events; configuration item events also need cmdb.read.
        [CmdbEvents.Created] = new(["id", "typeKey", "coreTypeKey", "status", "externalSource"], "configuration-items", CorePermissions.CmdbRead),
        [CmdbEvents.Updated] = new(["id", "typeKey", "changedFields", "status"], "configuration-items", CorePermissions.CmdbRead),
    };

    /// <param name="RequiredPermission">Needed besides <c>events.read</c> to receive the event, or null.</param>
    private sealed record EventSpec(string[] Fields, string SubjectPrefix, string? RequiredPermission = null);

    /// <summary>The permission needed besides <c>events.read</c> to see events of <paramref name="type"/>; null when none is.</summary>
    public static string? RequiredPermission(string type) => Specs.TryGetValue(type, out var spec) ? spec.RequiredPermission : null;

    /// <summary>Whether a holder of <paramref name="permissions"/> (which include events.read) may receive events of <paramref name="type"/>.</summary>
    public static bool MayReceive(string type, IEnumerable<string> permissions) =>
        Specs.TryGetValue(type, out var spec) && (spec.RequiredPermission is null || permissions.Contains(spec.RequiredPermission, StringComparer.Ordinal));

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

    public static IReadOnlyCollection<string> Types => Specs.Keys;

    public static bool IsPublic(string type) => Specs.ContainsKey(type);

    /// <summary>The public form of <paramref name="message"/>, or null when it isn't a public event or can't be read.</summary>
    public static PublishedEvent? From(OutboxMessage message, DateTimeOffset recordedAt)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!Specs.TryGetValue(message.Type, out var spec))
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

        if (payload?["id"] is not JsonValue idValue || !idValue.TryGetValue<string>(out var id) || !Guid.TryParse(id, out var subjectId))
        {
            return null;
        }

        var data = new JsonObject();
        foreach (var field in spec.Fields)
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

        return new PublishedEvent(message.Id, message.Type, $"{spec.SubjectPrefix}/{subjectId:D}", message.OccurredAt, recordedAt, data);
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
