using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.Auditing;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>
/// A sample service catalog, a policy that asks the requester's manager, and one request waiting for that manager:
/// sign in as <c>user</c> to see it in the portal and as <c>manager</c> to decide it.
/// </summary>
internal sealed partial class CatalogSampleData(
    ServiceDeskDbContext db,
    WorkItemService workItems,
    TimeProvider timeProvider,
    ILogger<CatalogSampleData> logger) : ISampleDataLoader
{
    private const string ManagerPolicyKey = "manager_approval";
    private static readonly EventCause Cause = new("sample-data", 0);

    internal sealed record SampleCatalogItem(
        string Key, string Name, string Summary, string Category, string Icon, string Group, bool NeedsManager, bool Justify, CatalogQuestion[] Questions, string? Description = null);

    internal static readonly SampleCatalogItem[] Items =
    [
        new("new_laptop", "New laptop", "A laptop for a new starter, or to replace an old one.", "hardware", "laptop", "service-desk", NeedsManager: true, Justify: true,
        [
            new("model", "Which model?", CatalogQuestionType.Choice, Required: true, Options: ["Standard 14\"", "Lightweight 13\"", "Performance 16\""]),
            new("performance_reason", "What do you need the extra performance for?", CatalogQuestionType.LongText, Required: true, ShowWhen: new("model", ["Performance 16\""])),
            new("accessories", "Accessories", CatalogQuestionType.MultiChoice, Options: ["Docking station", "Monitor", "Keyboard and mouse", "Headset"]),
            new("needed_by", "When do you need it?", CatalogQuestionType.Date, Help: "Allow ten working days for delivery."),
        ], "Delivered set up with the standard software. Return the old laptop to the Service Desk within a week."),
        new("application_access", "Access to an application", "Get access to a business application, or change what you can do in it.", "access", "key", "applications", NeedsManager: true, Justify: true,
        [
            new("application", "Which application?", CatalogQuestionType.Choice, Required: true, Options: ["Payroll", "Finance reporting", "Website CMS", "Other"]),
            new("other_application", "Name the application", CatalogQuestionType.Text, Required: true, ShowWhen: new("application", ["Other"])),
            new("temporary", "Is it temporary?", CatalogQuestionType.YesNo),
            new("until", "Until when?", CatalogQuestionType.Date, Required: true, ShowWhen: new("temporary", ["true"])),
        ]),
        new("software_install", "Install software", "Software from the approved list, installed on your laptop.", "software", "package", "service-desk", NeedsManager: false, Justify: false,
        [
            new("software", "Which software?", CatalogQuestionType.Text, Required: true),
            new("computer", "On which computer?", CatalogQuestionType.Text, Help: "The name on the sticker, such as lt-1234. Leave empty for your own laptop."),
        ]),
        new("shared_mailbox", "Shared mailbox", "A mailbox several people read, such as events@.", "access", "mail", "service-desk", NeedsManager: false, Justify: false,
        [
            new("address", "Address", CatalogQuestionType.Text, Required: true),
            new("owner", "Who owns it?", CatalogQuestionType.Person, Required: true, Help: "The owner decides who gets access."),
            new("members", "How many people will use it?", CatalogQuestionType.WholeNumber),
        ]),
        new("desk_move", "Move desk", "Move your equipment to another desk.", "workplace", "building", "service-desk", NeedsManager: false, Justify: false,
        [
            new("from_desk", "From desk", CatalogQuestionType.Text, Required: true),
            new("to_desk", "To desk", CatalogQuestionType.Text, Required: true),
            new("move_on", "Move on", CatalogQuestionType.Date, Required: true),
        ]),
    ];

    // After the other work items, so their numbers stay in order.
    public int Order => 35;

    // A catalog alone doesn't mean the database is in use; the work items loader checks for that.
    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => db.CatalogItems.AnyAsync(cancellationToken);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        using var actor = AuditActorScope.Begin(AuditActor.Automation(Cause.AutomationRule));
        var now = timeProvider.GetUtcNow();

        // An administrator may already have made a policy with this key: use it rather than replace it.
        var policy = await db.ApprovalPolicies.SingleOrDefaultAsync(p => p.Key == ManagerPolicyKey && p.CoreTypeKey == ApprovalGate.ServiceRequest, cancellationToken);
        if (policy is null)
        {
            policy = new ApprovalPolicy(OrderedIds.Next(now), ManagerPolicyKey, "Manager approval", ApprovalGate.ServiceRequest, changeType: null, now)
            {
                Description = "The manager of the person the request is for approves it.",
                Stages = [new("manager", "Manager approval", ApproverSource.RequesterManager)],
            };
            db.ApprovalPolicies.Add(policy);
        }

        var items = new Dictionary<string, CatalogItem>(StringComparer.Ordinal);
        foreach (var (sample, index) in Items.Select((s, i) => (s, i)))
        {
            var item = new CatalogItem(OrderedIds.Next(now), sample.Key, now)
            {
                Name = sample.Name,
                Summary = sample.Summary,
                Description = sample.Description,
                Category = sample.Category,
                Icon = sample.Icon,
                TypeKey = ApprovalGate.ServiceRequest,
                AssignmentGroupId = data.Get(SampleDataSet.Kinds.Group, sample.Group),
                ApprovalPolicyId = sample.NeedsManager ? policy.Id : null,
                RequiresJustification = sample.Justify,
                Questions = [.. sample.Questions.Select(CatalogForm.Normalize)],
                Order = index * 10,
            };
            db.CatalogItems.Add(item);
            items.Add(item.Key, item);
        }

        await db.SaveChangesAsync(cancellationToken);
        await RequestAsync(items["application_access"], policy, data, cancellationToken);
        LogLoaded(logger, items.Count);
    }

    /// <summary>A request from Uma User, which waits for their manager.</summary>
    private async Task RequestAsync(CatalogItem item, ApprovalPolicy policy, SampleDataSet data, CancellationToken cancellationToken)
    {
        var requester = data.Get(SampleDataSet.Kinds.Person, "user");
        CatalogAnswer Answer(string key, JsonNode value, string text)
        {
            var question = item.Questions.Single(q => q.Key == key);
            return new CatalogAnswer(key, question.Label, question.Type, value, text);
        }

        var created = await workItems.CreateCoreAsync(
            new WorkItemService.NewWorkItem(item.TypeKey, item.Name, Description: null, item.Priority, requester, requester, item.AssignmentGroupId, AssigneeId: null, Ext: null)
            {
                Itil = new JsonObject { ["businessJustification"] = "Covering month-end reporting while a colleague is away." },
                DefaultChannel = "portal",
                Catalog = new WorkItemService.NewCatalogRequest(item, [Answer("application", "Finance reporting", "Finance reporting"), Answer("temporary", false, "No")], policy),
            },
            [], Cause, cancellationToken);
        if (created.Value is not { } request)
        {
            throw new InvalidOperationException($"The sample catalog request couldn't be created: {string.Join(" ", created.Error?.Errors.Values.SelectMany(m => m) ?? [])}");
        }

        data.Add(SampleDataSet.Kinds.WorkItem, "finance-reporting-access", request.Item.Id);
    }

    [LoggerMessage(EventId = 4351, Level = LogLevel.Information, Message = "Loaded {Count} sample catalog items")]
    private static partial void LogLoaded(ILogger logger, int count);
}
