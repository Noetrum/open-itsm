using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.Auditing;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>
/// Three months of sample tickets: incidents, requests (from the catalog and by phone or email), problems and changes,
/// with their approvals, tasks and relations. <see cref="SampleTimeline"/> plays them; the tickets themselves are in
/// <see cref="SampleIncidents"/>, <see cref="SampleRequests"/>, <see cref="SampleCatalogRequests"/>,
/// <see cref="SampleProblems"/> and <see cref="SampleChanges"/>.
/// </summary>
internal sealed partial class ServiceDeskSampleData(
    ServiceDeskDbContext db,
    IServiceProvider services,
    ILogger<ServiceDeskSampleData> logger) : ISampleDataLoader
{
    internal static IReadOnlyList<SampleTicket> Tickets(SampleDataSet data) =>
        [.. SampleIncidents.All(data), .. SampleRequests.All(data), .. SampleProblems.All(data), .. SampleChanges.All(data)];

    internal static readonly (string Source, WorkItemRelationKind Kind, string Target)[] Relations =
    [
        ("vpn-outage", WorkItemRelationKind.CausedBy, "vpn-problem"),
        ("vpn-disconnects", WorkItemRelationKind.CausedBy, "vpn-problem"),
        ("vpn-disconnects-2", WorkItemRelationKind.DuplicateOf, "vpn-disconnects"),
        ("vpn-problem", WorkItemRelationKind.FixedBy, "vpn-capacity"),
        ("vpn-outage", WorkItemRelationKind.FixedBy, "vpn-failover"),
        ("crm-login", WorkItemRelationKind.CausedBy, "crm-problem"),
        ("crm-problem", WorkItemRelationKind.FixedBy, "crm-patch"),
        ("crm-problem", WorkItemRelationKind.RelatedTo, "crm-upgrade"),
        ("files-full", WorkItemRelationKind.FixedBy, "files-volume"),
        ("files-full", WorkItemRelationKind.CausedBy, "disk-growth-problem"),
        ("backup-failed", WorkItemRelationKind.CausedBy, "disk-growth-problem"),
        ("backup-failed", WorkItemRelationKind.FixedBy, "backup-cloud"),
        ("website-cert", WorkItemRelationKind.FixedBy, "website-cert-renewal"),
        ("website-cert", WorkItemRelationKind.CausedBy, "certificate-problem"),
        ("payroll-cert", WorkItemRelationKind.CausedBy, "certificate-problem"),
        ("website-down", WorkItemRelationKind.CausedBy, "website-pool-problem"),
        ("website-down", WorkItemRelationKind.FixedBy, "website-pool"),
        ("website-pool-problem", WorkItemRelationKind.RelatedTo, "website-pool"),
        ("portal-down", WorkItemRelationKind.FixedBy, "portal-db-failover"),
        ("portal-down", WorkItemRelationKind.CausedBy, "portal-db-problem"),
        ("portal-db-problem", WorkItemRelationKind.FixedBy, "portal-db-upgrade-2"),
        ("portal-db-upgrade-2", WorkItemRelationKind.RelatedTo, "portal-db-upgrade"),
        ("sso-down", WorkItemRelationKind.FixedBy, "sso-restart"),
        ("sso-down", WorkItemRelationKind.CausedBy, "sso-memory-problem"),
        ("wifi-guests", WorkItemRelationKind.FixedBy, "guest-network"),
        ("wifi-floor-2", WorkItemRelationKind.CausedBy, "wifi-problem"),
        ("wifi-slow-calls", WorkItemRelationKind.CausedBy, "wifi-problem"),
        ("wifi-problem", WorkItemRelationKind.FixedBy, "office-switches"),
        ("printer-jam", WorkItemRelationKind.CausedBy, "printer-problem"),
        ("printer-jam-2", WorkItemRelationKind.CausedBy, "printer-problem"),
        ("payroll-slow", WorkItemRelationKind.CausedBy, "payroll-problem"),
        ("payroll-problem", WorkItemRelationKind.FixedBy, "payroll-upgrade"),
    ];

    public int Order => 30;

    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => db.WorkItems.AnyAsync(cancellationToken);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        using var actor = AuditActorScope.Begin(AuditActor.Automation(SampleDataSet.ActorName));

        var timeline = new SampleTimeline(db, services, data);
        var tickets = Tickets(data);
        foreach (var ticket in tickets)
        {
            timeline.Add(ticket);
        }

        var items = await db.CatalogItems.AsNoTracking().ToDictionaryAsync(c => c.Key, StringComparer.Ordinal, cancellationToken);
        var policies = await db.ApprovalPolicies.AsNoTracking().ToDictionaryAsync(p => p.Id, cancellationToken);
        var requests = SampleCatalogRequests.All(data);
        foreach (var request in requests)
        {
            var item = items[request.Item];
            timeline.Add(request, item, item.ApprovalPolicyId is { } policy ? policies[policy] : null);
        }

        // One transaction: over a thousand small saves would each wait for the disk, and a failure leaves no half-loaded tickets.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await timeline.PlayAsync(cancellationToken);
        await RelateAsync(data, tickets.ToDictionary(t => t.Key, t => t.Raised, StringComparer.Ordinal), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogLoaded(logger, tickets.Count, requests.Count);
    }

    private async Task RelateAsync(SampleDataSet data, Dictionary<string, DateTimeOffset> raised, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var by = data.Get(SampleDataSet.Kinds.Person, "lead");
        foreach (var (source, kind, target) in Relations)
        {
            var at = new[] { raised[source], raised[target] }.Max();
            db.Relations.Add(new WorkItemRelation(OrderedIds.Next(at), data.Get(SampleDataSet.Kinds.WorkItem, source), kind, data.Get(SampleDataSet.Kinds.WorkItem, target), by, at));
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(EventId = 4350, Level = LogLevel.Information, Message = "Loaded {Count} sample tickets and {RequestCount} catalog requests")]
    private static partial void LogLoaded(ILogger logger, int count, int requestCount);
}
