using System.Text.Json.Serialization;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Automation.Contracts;

/// <summary>
/// Requests that automation actions send through the outbox. They're queued in the same transaction that records
/// the action as done, so each is sent exactly once per action even when a run resumes after a crash.
/// </summary>
public static class AutomationEvents
{
    /// <summary>A Notify action: tell people about a work item. The Notifications module delivers it.</summary>
    public const string Notify = "automation.notify";

    /// <summary>
    /// A CallWebhook action: send a thin event about a work item to one registered webhook. The Integrations module
    /// delivers it, and only to a webhook whose owner subscribed it to this event type.
    /// </summary>
    public const string Webhook = "automation.webhook";

    /// <param name="Id">The work item.</param>
    /// <param name="TypeKey">The work item's type.</param>
    /// <param name="Recipients">Who to tell, worked out from the item when the request is delivered.</param>
    /// <param name="Message">Plain text written by the rule.</param>
    /// <param name="RuleName">The rule's display name.</param>
    /// <param name="Cause">The rule and chain depth.</param>
    public sealed record NotifyPayload(Guid Id, string TypeKey, IReadOnlyList<NotifyRecipient> Recipients, string Message, string RuleName, EventCause Cause);

    /// <param name="Id">The work item.</param>
    /// <param name="TypeKey">The work item's type.</param>
    /// <param name="WebhookId">The only webhook that receives the event.</param>
    /// <param name="Cause">The rule and chain depth; receivers see the rule as <c>automationRule</c>.</param>
    public sealed record WebhookPayload(Guid Id, string TypeKey, Guid WebhookId, EventCause Cause);
}

/// <summary>
/// Who a Notify action reaches. Clients must accept values added in later versions (the API treats response
/// enums as extensible).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<NotifyRecipient>))]
public enum NotifyRecipient
{
    /// <summary>The item's requester.</summary>
    Requester = 0,

    /// <summary>The item's assignee, if any.</summary>
    Assignee = 1,

    /// <summary>The active members of the item's assignment group, if it isn't too large.</summary>
    AssignmentGroup = 2,
}
