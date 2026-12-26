using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Noetrum.Modules.ServiceDesk.Application.Alerts;

/// <summary>Whether an alert started or stopped.</summary>
public enum AlertAction
{
    Trigger = 0,
    Resolve = 1,
}

/// <summary>
/// An alert from any monitoring tool in one shape. <see cref="DedupKey"/> names one firing episode: repeats of the same
/// episode find the same work item, and the next episode after a resolve opens a new one.
/// </summary>
/// <param name="Severity"><c>critical</c>, <c>error</c>, <c>warning</c> or <c>info</c>; anything else counts as unknown.</param>
/// <param name="AlertKey">Names the alert across its episodes (say, Alertmanager's fingerprint), for the flap limit.</param>
public sealed record NormalizedAlert(string DedupKey, AlertAction Action, string Title, string? Description, string? Severity, string? AlertKey = null)
{
    /// <summary>The alert's identity across episodes; without one, each episode stands alone.</summary>
    public string Identity => AlertKey ?? DedupKey;
}

/// <summary>A payload that can't be read, with the JSON path of the problem.</summary>
public sealed class AlertFormatException(string path, string message) : Exception(message)
{
    public string Path { get; } = path;
}

/// <summary>
/// Reads the webhook payloads of supported monitoring tools. Every value in them is untrusted text: it's only ever
/// stored as plain text, trimmed to the field limits.
/// </summary>
public static class AlertFormats
{
    public const string Generic = "generic";
    public const string Alertmanager = "alertmanager";
    public const string AzureMonitor = "azure-monitor";
    public const string Datadog = "datadog";

    public static readonly IReadOnlyList<string> All = [Generic, Alertmanager, AzureMonitor, Datadog];

    /// <summary>Alertmanager's own default is unlimited; one request may carry at most this many alerts.</summary>
    public const int MaxAlertsPerRequest = 100;

    public static IReadOnlyList<NormalizedAlert> Parse(string format, JsonObject payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return format switch
        {
            Generic => [ParseGeneric(payload)],
            Alertmanager => ParseAlertmanager(payload),
            AzureMonitor => [ParseAzureMonitor(payload)],
            Datadog => [ParseDatadog(payload)],
            _ => throw new AlertFormatException("format", $"Unknown format '{format}'. Use one of: {string.Join(", ", All)}."),
        };
    }

    /// <summary>
    /// Noetrum's own shape: <c>{"dedupKey": "...", "action": "trigger" | "resolve", "title": "...", "description": "...",
    /// "severity": "critical" | "error" | "warning" | "info"}</c>.
    /// </summary>
    private static NormalizedAlert ParseGeneric(JsonObject payload)
    {
        var action = Text(payload, "action")?.ToUpperInvariant() switch
        {
            "TRIGGER" => AlertAction.Trigger,
            "RESOLVE" => AlertAction.Resolve,
            _ => throw new AlertFormatException("action", "Action must be trigger or resolve."),
        };
        var dedupKey = Required(payload, "dedupKey");
        var title = Text(payload, "title");
        if (action == AlertAction.Trigger && string.IsNullOrWhiteSpace(title))
        {
            throw new AlertFormatException("title", "A triggered alert needs a title.");
        }

        return new NormalizedAlert(dedupKey, action, title ?? dedupKey, Text(payload, "description"), Text(payload, "severity")?.ToLowerInvariant(), Text(payload, "alertKey"));
    }

    /// <summary>
    /// Prometheus Alertmanager's webhook (version 4). An alert's fingerprint names the alert; its <c>startsAt</c> names
    /// the firing episode, so the pair is the dedup key.
    /// </summary>
    private static List<NormalizedAlert> ParseAlertmanager(JsonObject payload)
    {
        if (payload["alerts"] is not JsonArray alerts)
        {
            throw new AlertFormatException("alerts", "An Alertmanager webhook has an alerts array.");
        }

        if (alerts.Count > MaxAlertsPerRequest)
        {
            throw new AlertFormatException("alerts", $"At most {MaxAlertsPerRequest} alerts per request (set max_alerts on the receiver).");
        }

        var result = new List<NormalizedAlert>(alerts.Count);
        for (var i = 0; i < alerts.Count; i++)
        {
            var path = $"alerts[{i}]";
            if (alerts[i] is not JsonObject alert)
            {
                throw new AlertFormatException(path, "Each alert is an object.");
            }

            var labels = alert["labels"] as JsonObject ?? [];
            var annotations = alert["annotations"] as JsonObject ?? [];
            var fingerprint = Text(alert, "fingerprint") ?? throw new AlertFormatException(path + ".fingerprint", "Alerts need a fingerprint.");
            var startsAt = Text(alert, "startsAt") ?? throw new AlertFormatException(path + ".startsAt", "Alerts need startsAt.");
            if (!DateTimeOffset.TryParse(startsAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var started))
            {
                throw new AlertFormatException(path + ".startsAt", "startsAt must be a timestamp.");
            }

            var action = Text(alert, "status") switch
            {
                "firing" => AlertAction.Trigger,
                "resolved" => AlertAction.Resolve,
                _ => throw new AlertFormatException(path + ".status", "Status must be firing or resolved."),
            };
            var name = Text(labels, "alertname") ?? "Alert";
            var description = new StringBuilder();
            AppendLine(description, Text(annotations, "description"));
            AppendLine(description, Text(alert, "generatorURL"));
            AppendLine(description, string.Join(", ", labels.Select(l => $"{l.Key}={Scalar(l.Value)}")));
            result.Add(new NormalizedAlert(
                $"{fingerprint}@{started.UtcTicks}",
                action,
                Text(annotations, "summary") is { } summary ? $"{name}: {summary}" : name,
                description.Length == 0 ? null : description.ToString().TrimEnd(),
                Text(labels, "severity")?.ToLowerInvariant(),
                fingerprint));
        }

        return result;
    }

    /// <summary>Azure Monitor's common alert schema. The alert id stays the same from firing to resolved.</summary>
    private static NormalizedAlert ParseAzureMonitor(JsonObject payload)
    {
        if (Text(payload, "schemaId") != "azureMonitorCommonAlertSchema" || payload["data"]?["essentials"] is not JsonObject essentials)
        {
            throw new AlertFormatException("schemaId", "Turn on the common alert schema in the action group.");
        }

        var action = Text(essentials, "monitorCondition") switch
        {
            "Fired" => AlertAction.Trigger,
            "Resolved" => AlertAction.Resolve,
            _ => throw new AlertFormatException("data.essentials.monitorCondition", "monitorCondition must be Fired or Resolved."),
        };
        var description = new StringBuilder();
        AppendLine(description, Text(essentials, "description"));
        if (essentials["alertTargetIDs"] is JsonArray targets)
        {
            AppendLine(description, string.Join(", ", targets.Select(Scalar)));
        }

        var severity = Text(essentials, "severity") switch
        {
            "Sev0" => "critical",
            "Sev1" => "error",
            "Sev2" => "warning",
            "Sev3" or "Sev4" => "info",
            _ => null,
        };
        return new NormalizedAlert(
            Required(essentials, "alertId", "data.essentials.alertId"),
            action,
            Text(essentials, "alertRule") ?? "Azure Monitor alert",
            description.Length == 0 ? null : description.ToString().TrimEnd(),
            severity,
            // Each firing gets a new alert id; the rule and what it fired on name the alert across them.
            Text(essentials, "alertRule") is { } rule
                ? rule + "|" + (essentials["alertTargetIDs"] is JsonArray ids ? string.Join(",", ids.Select(Scalar)) : string.Empty)
                : null);
    }

    /// <summary>
    /// Datadog webhooks have no fixed payload; the README gives the template this reads. The alert cycle key names
    /// the firing episode.
    /// </summary>
    private static NormalizedAlert ParseDatadog(JsonObject payload)
    {
        var transition = Text(payload, "transition") ?? throw new AlertFormatException("transition", "Send $ALERT_TRANSITION as transition.");
        var action = transition switch
        {
            "Recovered" => AlertAction.Resolve,
            "Triggered" or "Re-Triggered" or "Warn" or "No Data" or "Renotify" => AlertAction.Trigger,
            _ => throw new AlertFormatException("transition", $"Unknown transition '{transition}'."),
        };
        var id = Required(payload, "id");

        // Without the cycle key every episode would share one id, and alerts after the first resolve would be lost.
        var cycle = Required(payload, "cycle");
        var description = new StringBuilder();
        AppendLine(description, Text(payload, "body"));
        AppendLine(description, Text(payload, "link"));
        var severity = Text(payload, "alertType") switch
        {
            "error" => "error",
            "warning" => "warning",
            "info" or "success" => "info",
            _ => null,
        };
        if (Text(payload, "priority") is "P1")
        {
            severity = "critical";
        }

        return new NormalizedAlert(
            $"{id}@{cycle}",
            action,
            Text(payload, "title") ?? "Datadog alert",
            description.Length == 0 ? null : description.ToString().TrimEnd(),
            severity,
            id);
    }

    /// <summary>
    /// The external id an alert's dedup key is stored under. Keys that wouldn't fit (too long, slashes, control
    /// characters) are hashed, so any key works and the same key always maps to the same id.
    /// </summary>
    public static string ExternalId(string dedupKey)
    {
        ArgumentNullException.ThrowIfNull(dedupKey);
        var candidate = "alert:" + dedupKey;
        // Keys that look like a hashed id are hashed too, so no key can collide with another key's hash.
        return Domain.ExternalRef.IsValidExternalId(candidate) && !dedupKey.StartsWith("sha256:", StringComparison.Ordinal)
            ? candidate
            : "alert:sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(dedupKey)));
    }

    /// <summary>The work item priority for an alert severity: critical 1, error 2, warning 3, info 4; unknown 3.</summary>
    public static int Priority(string? severity) => severity switch
    {
        "critical" => 1,
        "error" => 2,
        "info" => 4,
        _ => 3,
    };

    private static string Required(JsonObject node, string key, string? path = null) =>
        Text(node, key) is { Length: > 0 } value ? value : throw new AlertFormatException(path ?? key, $"{path ?? key} is required.");

    private static string? Text(JsonObject node, string key) =>
        node[key] is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.GetValue<string>().Trim() is { Length: > 0 } text ? text : null;

    private static string Scalar(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : node?.ToJsonString() ?? "null";

    private static void AppendLine(StringBuilder builder, string? line)
    {
        if (!string.IsNullOrWhiteSpace(line))
        {
            builder.AppendLine(line);
        }
    }
}
