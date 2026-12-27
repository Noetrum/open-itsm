using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>
/// Sample incidents, service requests, problems and changes in various states. They're created and moved through
/// their lifecycles as automation would (validation, rules, lifecycles, SLA timers and events all apply), so the
/// result looks like real use. Everyday tickets of the past month come from <see cref="SampleTicketHistory"/>. Their history is attributed to <see cref="Cause"/>.
/// </summary>
internal sealed partial class ServiceDeskSampleData(
    ServiceDeskDbContext db,
    IServiceProvider services,
    ILogger<ServiceDeskSampleData> logger) : ISampleDataLoader
{
    private static readonly EventCause Cause = new(SampleDataSet.ActorName, 0);

    /// <param name="Steps">Merge patches applied in order after creating, such as ITIL fields and then each status move.</param>
    internal sealed record SampleItem(
        string Key, string TypeKey, string Title, string Description, string Requester, int Priority, string Group, string? Assignee,
        Func<SampleDataSet, JsonObject[]> Steps, (string Visibility, string Body)[]? Notes = null)
    {
        /// <summary>When it was raised.</summary>
        public Func<SampleDataSet, DateTimeOffset> Raised { get; init; } = data => data.Now.AddHours(-4);

        /// <summary>From raising it to the second step, usually starting work.</summary>
        public TimeSpan PickedUpAfter { get; init; } = TimeSpan.FromMinutes(40);

        /// <summary>From raising it to the third step, usually resolving it. Any later step follows a day after.</summary>
        public TimeSpan FinishedAfter { get; init; } = TimeSpan.FromHours(2);
    }

    internal static IReadOnlyList<SampleItem> Items => [.. Current, .. SampleTicketHistory.Items];

    private static SampleItem[] Current =>
    [
        new("vpn-outage", "incident", "VPN unavailable for all remote staff",
            "Nobody working from home can connect to the VPN since 08:40. The client times out.", "priya", 1, "network", "lead",
            _ => [Itil("network", "vpn", "phone", impact: 1, urgency: 1).With("severity", 1).With("majorIncident", true), Status("in_progress")],
            [("Internal", "Gateway vpn-gw-01 at 100% CPU. Failing over to the standby unit."), ("Public", "We know about the VPN outage and are working on it. Next update within 30 minutes.")]) { Raised = data => data.Now.AddHours(-2) },
        new("vpn-disconnects", "incident", "VPN drops every 30 minutes",
            "My VPN connection drops roughly every half hour and I have to sign in again.", "tom", 3, "network", "lead",
            _ => [Itil("network", "vpn", "email", impact: 3, urgency: 2).With("severity", 3), Status("in_progress"),
                Status("resolved").With("resolutionCode", "solved_workaround").With("resolutionNotes", "Reconnect workaround while the gateway capacity problem is fixed (see the linked problem).")]) { Raised = data => data.Now.AddHours(-75) },
        new("payroll-slow", "incident", "Payroll screens take a minute to load",
            "Opening an employee record in payroll takes about a minute since this morning.", "sofia", 2, "applications", "agent",
            _ => [Itil("software", "performance", "portal", impact: 2, urgency: 2).With("severity", 2), Status("in_progress"), Status("on_hold")],
            [("Public", "Thanks Sofia. Which screens are slow: all of them, or only employee records?"), ("Internal", "payroll-db shows long-running queries; waiting for the requester's answer.")]) { Raised = data => data.Now.AddHours(-5) },
        new("laptop-screen", "incident", "Laptop screen flickering",
            "The screen on my laptop flickers when I move the lid.", "user", 4, "service-desk", null,
            _ => [Itil("hardware", "laptop", "portal", impact: 3, urgency: 3).With("severity", 4)]) { Raised = data => data.Now.AddHours(-26) },
        new("password-locked", "incident", "Locked out after password change",
            "I changed my password this morning and now my account is locked.", "daniel", 3, "service-desk", "agent",
            _ => [Itil("access", "locked_account", "phone", impact: 3, urgency: 1).With("severity", 3), Status("in_progress"),
                Status("resolved").With("resolutionCode", "user_guidance").With("resolutionNotes", "Unlocked the account; the phone still had the old password saved."), Status("closed")]) { Raised = data => data.Now.AddHours(-50) },
        new("website-down", "incident", "Public website returns error 502",
            "Monitoring: www.noetrum.test returned HTTP 502 for 5 minutes.", "mei", 1, "applications", "agent",
            _ => [Itil("software", "application_error", "monitoring", impact: 1, urgency: 1).With("severity", 1), Status("in_progress"),
                Status("resolved").With("resolutionCode", "solved_permanently").With("resolutionNotes", "The CMS worker pool was exhausted; raised the limit and restarted it.")]) { Raised = data => data.Now.AddHours(-98) },
        new("printer-jam", "incident", "Second-floor printer keeps jamming",
            "The printer by the kitchen on the second floor jams on every other page.", "lucas", 4, "service-desk", null,
            _ => [Itil("hardware", "printer", "walk_in", impact: 3, urgency: 3).With("severity", 4)]) { Raised = data => data.Now.AddHours(-30) },

        new("new-laptop", "service_request", "Laptop for a new starter",
            "Lucas joins the finance team on the 1st and needs a laptop.", "priya", 3, "service-desk", "agent",
            d => [Itil("hardware", "new_device", "portal", impact: 3, urgency: 2)
                    .With("requestedForId", d.Get(SampleDataSet.Kinds.Person, "lucas").ToString())
                    .With("dueAt", Iso(d.Now.AddDays(10)))
                    .With("businessJustification", "New finance analyst starting on the 1st; needs a standard laptop with the finance software."),
                Status("in_progress")]) { Raised = data => data.Now.AddHours(-72) },
        new("vpn-access", "service_request", "VPN access for a contractor",
            "Please give our auditor VPN access for the next two weeks.", "tom", 3, "service-desk", null,
            d => [Itil("access", "new_account", "email", impact: 3, urgency: 3)
                .With("dueAt", Iso(d.Now.AddDays(3)))
                .With("businessJustification", "External audit fieldwork; access ends when the audit closes.")]) { Raised = data => data.Now.AddHours(-20) },
        new("install-vscode", "service_request", "Install Visual Studio Code",
            "I need VS Code for editing scripts.", "user", 4, "service-desk", "agent",
            _ => [Itil("software", "install_software", "portal", impact: 3, urgency: 3).With("businessJustification", "Maintaining the team's reporting scripts."),
                Status("in_progress"), Status("resolved").With("resolutionCode", "fulfilled").With("resolutionNotes", "Installed from the software centre."), Status("closed")]) { Raised = data => data.Now.AddHours(-120) },
        new("finance-mailbox", "service_request", "Access to the finance shared mailbox",
            "I've moved to the finance team and need the finance@ shared mailbox.", "sofia", 3, "service-desk", "agent",
            _ => [Itil("access", "permission_change", "portal", impact: 3, urgency: 2).With("businessJustification", "Moved to finance; the mailbox is part of the role."), Status("in_progress")]) { Raised = data => data.Now.AddHours(-28) },

        new("vpn-problem", "problem", "Recurring VPN gateway overload",
            "The VPN gateway runs out of capacity on busy mornings, causing outages and drop-outs.", "lead", 2, "network", "lead",
            _ => [new JsonObject
                {
                    ["category"] = "network", ["subcategory"] = "vpn", ["impact"] = 2, ["urgency"] = 2,
                    ["rootCause"] = "vpn-gw-01 is sized for 200 concurrent users; more than 350 now connect on busy mornings.",
                    ["workaround"] = "Reconnect when the client drops; staff in the office can use the wired network instead.",
                    ["knownError"] = true,
                },
                Status("in_progress")]) { Raised = data => data.Now.AddHours(-70) },

        new("vpn-capacity", "change", "Add a second VPN gateway",
            "Install a second gateway and load-balance remote access between the two.", "lead", 2, "network", "lead",
            d => [Change("network", "normal", risk: 2, impact: 2, At(d, days: 9, hour: 20), hours: 3,
                "1. Rack and cable vpn-gw-02. 2. Apply the gateway configuration. 3. Add both gateways to the load balancer pool.",
                "Remove vpn-gw-02 from the pool; vpn-gw-01 keeps serving all users.",
                "Connect test users through each gateway; check failover by disabling one.")]) { Raised = data => data.Now.AddHours(-48) },
        new("firewall-upgrade", "change", "Upgrade edge firewall firmware to 7.6",
            "Vendor security advisory: upgrade fw-edge-01 from 7.4.5 to 7.6.1.", "lead", 2, "network", "lead",
            d => [Change("security", "normal", risk: 2, impact: 2, At(d, days: 6, hour: 22), hours: 2,
                "Back up the configuration, upload firmware 7.6.1, reboot during the window.",
                "Boot the previous firmware image from the backup partition and restore the configuration.",
                "Check VPN, website and mail traffic through the firewall after the reboot.")]) { Raised = data => data.Now.AddHours(-24) },
        new("db-patching", "change", "Monthly OS patching for srv-db-01",
            "Standard monthly operating system patches for the payroll database server.", "agent", 3, "server-team", "agent",
            d => [Change("infrastructure", "standard", risk: 3, impact: 3, d.Now.AddHours(-1), hours: 2,
                "Apply the approved monthly patch bundle and reboot.", "Roll back the patch bundle from the package history.", "Check payroll-db accepts connections after the reboot."),
                Status("in_progress")]) { Raised = data => data.Now.AddHours(-6), PickedUpAfter = TimeSpan.FromHours(4) },
    ];

    private static readonly (string Source, WorkItemRelationKind Kind, string Target)[] Relations =
    [
        ("vpn-outage", WorkItemRelationKind.CausedBy, "vpn-problem"),
        ("vpn-disconnects", WorkItemRelationKind.CausedBy, "vpn-problem"),
        ("vpn-problem", WorkItemRelationKind.FixedBy, "vpn-capacity"),
        ("crm-login", WorkItemRelationKind.CausedBy, "crm-problem"),
    ];

    public int Order => 30;

    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => db.WorkItems.AnyAsync(cancellationToken);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);

        // The real service on a clock set to when each thing happened. The audit trail still says when it was loaded.
        var clock = new SampleClock(data.Now);
        var workItems = new WorkItemAutomation(db, ActivatorUtilities.CreateInstance<WorkItemService>(services, clock), services.GetRequiredService<ILogger<WorkItemAutomation>>());

        // Oldest first, so numbers follow the dates.
        foreach (var sample in Items.OrderBy(i => i.Raised(data)))
        {
            var raised = sample.Raised(data);
            clock.MoveTo(raised);
            var created = await workItems.CreateAsync(
                new AutomationWorkItemRequest(
                    sample.TypeKey, sample.Title, data.Get(SampleDataSet.Kinds.Person, sample.Requester), sample.Description, sample.Priority,
                    data.Get(SampleDataSet.Kinds.Group, sample.Group),
                    sample.Assignee is null ? null : data.Get(SampleDataSet.Kinds.Person, sample.Assignee)),
                Cause, cancellationToken);
            if (!created.Succeeded || created.WorkItemId is not { } id)
            {
                // Sample data is fixed, so a failure means it fell out of step with the code; the tests catch that.
                throw new InvalidOperationException($"Sample work item '{sample.Key}' couldn't be created: {string.Join(" ", created.Errors)}");
            }

            data.Add(SampleDataSet.Kinds.WorkItem, sample.Key, id);
            foreach (var (step, index) in sample.Steps(data).Select((s, i) => (s, i)))
            {
                clock.MoveTo(raised + index switch
                {
                    0 => TimeSpan.FromMinutes(2),
                    1 => sample.PickedUpAfter,
                    2 => sample.FinishedAfter,
                    _ => sample.FinishedAfter + TimeSpan.FromDays(1),
                });
                var updated = await workItems.UpdateAsync(id, step, Cause, cancellationToken);
                if (!updated.Succeeded)
                {
                    throw new InvalidOperationException($"Sample work item '{sample.Key}' couldn't be updated with {step.ToJsonString()}: {string.Join(" ", updated.Errors)}");
                }
            }

            foreach (var (visibility, body) in sample.Notes ?? [])
            {
                clock.Advance(TimeSpan.FromMinutes(5));
                await workItems.AddNoteAsync(id, OrderedIds.Next(clock.GetUtcNow()), body, visibility, Cause, cancellationToken);
            }
        }

        var by = data.Get(SampleDataSet.Kinds.Person, "lead");
        foreach (var (source, kind, target) in Relations)
        {
            db.Relations.Add(new WorkItemRelation(OrderedIds.Next(data.Now), data.Get(SampleDataSet.Kinds.WorkItem, source), kind, data.Get(SampleDataSet.Kinds.WorkItem, target), by, data.Now));
        }

        await db.SaveChangesAsync(cancellationToken);
        LogLoaded(logger, Items.Count);
    }

    internal static JsonObject Itil(string category, string? subcategory, string channel, int impact, int urgency) =>
        new() { ["category"] = category, ["subcategory"] = subcategory, ["channel"] = channel, ["impact"] = impact, ["urgency"] = urgency };

    internal static JsonObject Status(string status) => new() { ["status"] = status };

    internal static JsonObject Change(string category, string changeType, int risk, int impact, DateTimeOffset start, int hours, string implementation, string backout, string test) =>
        new()
        {
            ["category"] = category,
            ["changeType"] = changeType,
            ["risk"] = risk,
            ["impact"] = impact,
            ["plannedStartAt"] = Iso(start),
            ["plannedEndAt"] = Iso(start.AddHours(hours)),
            ["implementationPlan"] = implementation,
            ["backoutPlan"] = backout,
            ["testPlan"] = test,
        };

    /// <summary>A whole hour (UTC) some days from when loading started.</summary>
    internal static DateTimeOffset At(SampleDataSet data, int days, int hour) =>
        new DateTimeOffset(data.Now.UtcDateTime.Date, TimeSpan.Zero).AddDays(days).AddHours(hour);

    internal static string Iso(DateTimeOffset at) => at.ToString("O", CultureInfo.InvariantCulture);

    [LoggerMessage(EventId = 4350, Level = LogLevel.Information, Message = "Loaded {Count} sample work items")]
    private static partial void LogLoaded(ILogger logger, int count);
}

internal static class SampleJson
{
    public static JsonObject With(this JsonObject patch, string key, JsonNode? value)
    {
        patch[key] = value;
        return patch;
    }
}
