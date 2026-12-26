using Microsoft.EntityFrameworkCore;
using Noetrum.Authorization;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Integrations.Contracts;
using Noetrum.Modules.Integrations.Data;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>Webhooks whose owners subscribed them to <c>automation.webhook</c> (see <see cref="IWebhookTargets"/>).</summary>
internal sealed class AutomationWebhookTargets(IntegrationsDbContext db) : IWebhookTargets
{
    public async Task<IReadOnlyList<WebhookTarget>> ListAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Webhooks.AsNoTracking()
            .Where(w => w.EventTypes.Contains(AutomationEvents.Webhook))
            .Join(db.Clients, w => w.IntegrationClientId, c => c.Id, (w, c) => new
            {
                w.Id,
                w.Name,
                IsActive = w.IsEnabled && c.IsEnabled && c.Permissions.Contains(CorePermissions.EventsRead),
            })
            .OrderBy(t => t.Name)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new WebhookTarget(r.Id, r.Name, r.IsActive))];
    }
}
