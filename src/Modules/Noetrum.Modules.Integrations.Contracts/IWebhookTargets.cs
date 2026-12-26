namespace Noetrum.Modules.Integrations.Contracts;

/// <summary>A webhook that automation rules may call. It carries no URL or secret.</summary>
/// <param name="IsActive">Enabled, and its client is enabled and holds <c>events.read</c>, so a call would be delivered now.</param>
public sealed record WebhookTarget(Guid Id, string Name, bool IsActive);

/// <summary>
/// The webhooks automation may call: those whose owners subscribed them to <c>automation.webhook</c>. Owners opt
/// in, so automation administrators can't send traffic to webhooks registered for other purposes.
/// </summary>
public interface IWebhookTargets
{
    Task<IReadOnlyList<WebhookTarget>> ListAsync(CancellationToken cancellationToken);
}
