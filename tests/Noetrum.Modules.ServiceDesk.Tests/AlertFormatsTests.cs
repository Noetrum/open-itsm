using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application.Alerts;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class AlertFormatsTests
{
    private static JsonObject Json(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Azure_monitor_common_schema_keeps_one_key_from_fired_to_resolved()
    {
        const string Template = """
            {"schemaId": "azureMonitorCommonAlertSchema", "data": {"essentials": {
              "alertId": "/subscriptions/1/providers/Microsoft.AlertsManagement/alerts/abc", "alertRule": "CPU high",
              "severity": "Sev1", "monitorCondition": "CONDITION", "description": "CPU over 90%",
              "alertTargetIDs": ["/subscriptions/1/resourceGroups/rg/providers/Microsoft.Compute/virtualMachines/vm1"]}}}
            """;
        var fired = Assert.Single(AlertFormats.Parse(AlertFormats.AzureMonitor, Json(Template.Replace("CONDITION", "Fired", StringComparison.Ordinal))));
        var resolved = Assert.Single(AlertFormats.Parse(AlertFormats.AzureMonitor, Json(Template.Replace("CONDITION", "Resolved", StringComparison.Ordinal))));

        Assert.Equal((AlertAction.Trigger, "CPU high", "error"), (fired.Action, fired.Title, fired.Severity));
        Assert.Contains("virtualMachines/vm1", fired.Description, StringComparison.Ordinal);
        Assert.Equal(AlertAction.Resolve, resolved.Action);
        Assert.Equal(fired.DedupKey, resolved.DedupKey);

        // A later firing has a new alert id; the rule and its targets name the alert across firings.
        var later = Assert.Single(AlertFormats.Parse(AlertFormats.AzureMonitor, Json(Template.Replace("CONDITION", "Fired", StringComparison.Ordinal).Replace("/abc", "/def", StringComparison.Ordinal))));
        Assert.NotEqual(fired.DedupKey, later.DedupKey);
        Assert.Equal(fired.Identity, later.Identity);
    }

    [Fact]
    public void Azure_monitor_needs_the_common_schema()
    {
        var ex = Assert.Throws<AlertFormatException>(() => AlertFormats.Parse(AlertFormats.AzureMonitor, Json("""{"data": {}}""")));
        Assert.Contains("common alert schema", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Triggered", AlertAction.Trigger)]
    [InlineData("Re-Triggered", AlertAction.Trigger)]
    [InlineData("Warn", AlertAction.Trigger)]
    [InlineData("Recovered", AlertAction.Resolve)]
    public void Datadog_transitions_map_to_actions_within_one_cycle(string transition, AlertAction expected)
    {
        var alert = Assert.Single(AlertFormats.Parse(AlertFormats.Datadog, Json(
            $$"""{"id": "123", "cycle": "c9", "transition": "{{transition}}", "title": "[P1] Disk", "body": "Low disk", "priority": "P1", "alertType": "error"}""")));
        Assert.Equal((expected, "123@c9", "critical", "123"), (alert.Action, alert.DedupKey, alert.Severity, alert.Identity));
    }

    [Theory]
    [InlineData("""{"id": "1", "cycle": "c", "transition": "Muted"}""", "transition")]
    [InlineData("""{"id": "1", "transition": "Triggered"}""", "cycle")]
    public void Datadog_payloads_need_a_known_transition_and_a_cycle(string json, string path) =>
        Assert.Equal(path, Assert.Throws<AlertFormatException>(() => AlertFormats.Parse(AlertFormats.Datadog, Json(json))).Path);

    [Fact]
    public void A_key_shaped_like_a_hash_cannot_collide_with_a_hashed_key()
    {
        var hashed = AlertFormats.ExternalId("/x");
        Assert.NotEqual(hashed, AlertFormats.ExternalId(hashed["alert:".Length..]));
    }

    [Fact]
    public void Alertmanager_batches_are_bounded()
    {
        var alerts = new JsonArray([.. Enumerable.Range(0, AlertFormats.MaxAlertsPerRequest + 1).Select(_ => (JsonNode)new JsonObject())]);
        var ex = Assert.Throws<AlertFormatException>(() => AlertFormats.Parse(AlertFormats.Alertmanager, new JsonObject { ["alerts"] = alerts }));
        Assert.Equal("alerts", ex.Path);
    }

    [Fact]
    public void Generic_triggers_need_a_title()
    {
        var ex = Assert.Throws<AlertFormatException>(() => AlertFormats.Parse(AlertFormats.Generic, Json("""{"dedupKey": "k", "action": "trigger"}""")));
        Assert.Equal("title", ex.Path);
    }

    [Fact]
    public void Dedup_keys_that_cannot_be_external_ids_are_hashed_stably()
    {
        Assert.Equal("alert:db-1 disk", AlertFormats.ExternalId("db-1 disk"));
        var slashed = AlertFormats.ExternalId("/subscriptions/1/alerts/abc");
        Assert.StartsWith("alert:sha256:", slashed, StringComparison.Ordinal);
        Assert.Equal(slashed, AlertFormats.ExternalId("/subscriptions/1/alerts/abc"));
        Assert.NotEqual(slashed, AlertFormats.ExternalId("/subscriptions/1/alerts/abd"));
        Assert.StartsWith("alert:sha256:", AlertFormats.ExternalId(new string('k', 300)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("critical", 1)]
    [InlineData("error", 2)]
    [InlineData("warning", 3)]
    [InlineData("info", 4)]
    [InlineData(null, 3)]
    [InlineData("page", 3)]
    public void Severity_sets_priority(string? severity, int priority) => Assert.Equal(priority, AlertFormats.Priority(severity));

    [Fact]
    public void Generic_alerts_name_themselves_across_episodes_only_when_they_send_an_alert_key()
    {
        var keyed = Assert.Single(AlertFormats.Parse(AlertFormats.Generic, Json("""{"dedupKey": "disk@1", "alertKey": "disk", "action": "trigger", "title": "Disk"}""")));
        var unkeyed = Assert.Single(AlertFormats.Parse(AlertFormats.Generic, Json("""{"dedupKey": "disk@1", "action": "trigger", "title": "Disk"}""")));
        Assert.Equal(("disk", "disk@1"), (keyed.Identity, unkeyed.Identity));
    }
}
