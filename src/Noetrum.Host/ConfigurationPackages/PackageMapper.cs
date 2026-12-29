using System.Text.Json.Nodes;
using Noetrum.Modules.Automation.Application;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Modules.Sla.Application;

namespace Noetrum.Host.ConfigurationPackages;

/// <summary>A packaged entry as the module's own create request, with ids instead of names.</summary>
/// <param name="Problems">Names that couldn't be found here.</param>
internal sealed record PackageEntry<TRequest>(string Key, TRequest Request, IReadOnlyList<string> Problems);

/// <summary>
/// Converts between a package's entries, which name groups, people and webhooks, and the modules' requests, which hold
/// their ids. The modules check the requests, so malformed entries (null steps, say) pass through for them to report.
/// </summary>
internal sealed class PackageMapper(PackageReferences references)
{
    public static CreateSlaCalendarRequest ToRequest(SlaCalendarDto c) =>
        new(c.Key, c.Name, c.TimeZone, c.AlwaysOpen, c.Hours, c.Holidays, c.Description);

    public static CreateSlaPolicyRequest ToRequest(SlaPolicyDto p) =>
        new(p.Key, p.Name, p.TypeKey, p.CalendarKey, p.ResponseMinutes, p.ResolutionMinutes, p.Condition, p.Description, p.IsEnabled, p.Order);

    public static CreateApprovalPolicyRequest ToRequest(ApprovalPolicyDto p) =>
        new(p.Key, p.Name, p.Description, p.CoreTypeKey, p.ChangeType, p.IsActive, p.Stages);

    public static CreateCatalogItemRequest ToRequest(CatalogItemDto c) => new(c.Key, new SaveCatalogItemRequest(
        c.Name, c.Summary, c.Description, c.Category, c.Icon, c.TypeKey, c.AssignmentGroup?.Id, c.Priority, c.ApprovalPolicyKey, c.RequiresJustification, c.Questions, c.Order,
        c.IsActive, c.Tasks));

    public static CreateWorkItemCommandRequest ToRequest(WorkItemCommandDto c) =>
        new(c.Key, c.TypeKey, c.Name, c.Patch, c.Order, c.IsActive, c.NoteTemplate, c.NoteVisibility, c.Roles);

    public static CreateCiCommandRequest ToRequest(CiCommandDto c) => new(c.Key, c.TypeKey, c.Name, c.Patch, c.Order, c.IsActive, c.Roles);

    public static CreateAutomationRuleRequest ToRequest(AutomationRuleDto r) =>
        new(r.Key, r.Name, r.TypeKey, r.Triggers, r.Actions, r.Condition, r.Description, r.IsEnabled, r.Order, r.Schedule);

    public async Task<PackageType> ToPackageAsync(PackageType type, CancellationToken cancellationToken) => type with
    {
        Fields = await MapAsync(type.Fields, async f => f with { RequiredWhen = await NameAsync(f.RequiredWhen, cancellationToken) }),
        Rules = await MapAsync(type.Rules, async r => r with
        {
            Condition = await NameAsync(r.Condition, cancellationToken),
            Value = await references.NameInAsync(r.Value, cancellationToken),
            Assignments = await NameAsync(r.Assignments, cancellationToken),
        }),
    };

    public async Task<CreateSlaPolicyRequest> ToPackageAsync(SlaPolicyDto p, CancellationToken cancellationToken) =>
        ToRequest(p) with { Condition = await NameAsync(p.Condition, cancellationToken) };

    public async Task<PackageApprovalPolicy> ToPackageAsync(ApprovalPolicyDto p, CancellationToken cancellationToken) => new(
        p.Key, p.Name, p.Description, p.CoreTypeKey, p.ChangeType, p.IsActive,
        await MapAsync(p.Stages, async s => new PackageApprovalStage(s.Key, s.Name, s.Source, s.GroupKey, await references.NamePersonAsync(s.PersonId, cancellationToken), s.ApproverGroupSuffix)));

    public async Task<PackageCatalogItem> ToPackageAsync(CatalogItemDto c, CancellationToken cancellationToken) => new(
        c.Key, c.Name, c.Summary, c.Description, c.Category, c.Icon, c.TypeKey, await references.NameGroupAsync(c.AssignmentGroup?.Id, cancellationToken), c.Priority, c.ApprovalPolicyKey,
        c.RequiresJustification, c.Questions, c.Order, c.IsActive,
        await MapAsync(c.Tasks, async t => new PackageCatalogTask(t.Title, t.Description, await references.NameGroupAsync(t.AssignmentGroupId, cancellationToken))));

    public async Task<CreateWorkItemCommandRequest> ToPackageAsync(WorkItemCommandDto c, CancellationToken cancellationToken) =>
        ToRequest(c) with { Patch = await NameAsync(c.Patch, cancellationToken) ?? [] };

    public async Task<CreateCiCommandRequest> ToPackageAsync(CiCommandDto c, CancellationToken cancellationToken) =>
        ToRequest(c) with { Patch = await NameAsync(c.Patch, cancellationToken) ?? [] };

    public async Task<PackageAutomationRule> ToPackageAsync(AutomationRuleDto r, CancellationToken cancellationToken) => new(
        r.Key, r.Name, r.TypeKey, r.Triggers,
        await MapAsync(r.Actions, async a => new PackageAutomationAction(
            a.Kind,
            await NameAsync(a.Assignments, cancellationToken),
            await references.NameGroupAsync(a.AssignmentGroupId, cancellationToken),
            await references.NamePersonAsync(a.AssigneeId, cancellationToken),
            a.Status,
            a.TypeKey,
            await references.NameInAsync(a.Title, cancellationToken),
            await references.NameInAsync(a.Description, cancellationToken),
            a.Priority,
            await NameAsync(a.Ext, cancellationToken),
            await references.NameInAsync(a.Body, cancellationToken),
            a.Visibility,
            a.Recipients,
            await references.NameInAsync(a.Message, cancellationToken),
            await references.NameWebhookAsync(a.WebhookId, cancellationToken))) ?? [],
        await NameAsync(r.Condition, cancellationToken), r.Description, r.IsEnabled, r.Order,
        r.Schedule is { } schedule ? schedule with { Filter = await NameAsync(schedule.Filter, cancellationToken) ?? [] } : null);

    /// <summary>The type with ids for names. Problems are reported by the kind and key of the field or rule they are in.</summary>
    public async Task<PackageType> FromPackageAsync(PackageType type, Dictionary<(string Kind, string Key), List<string>> problems, CancellationToken cancellationToken)
    {
        async Task<T> TrackAsync<T>(string kind, string key, Func<List<string>, Task<T>> convert)
        {
            var found = new List<string>();
            var converted = await convert(found);
            if (found.Count > 0)
            {
                problems[(kind, $"{type.Key}.{key}")] = found;
            }

            return converted;
        }

        return type with
        {
            Fields = await MapAsync(type.Fields, f => TrackAsync("field", f.Key, async found =>
                f with { RequiredWhen = await FindAsync(f.RequiredWhen, "requiredWhen", found, cancellationToken) })),
            Rules = await MapAsync(type.Rules, r => TrackAsync("rule", r.RuleKey, async found => r with
            {
                Condition = await FindAsync(r.Condition, "condition", found, cancellationToken),
                Value = await references.FindInAsync(r.Value, "value", found, cancellationToken),
                Assignments = await FindAsync(r.Assignments, "assignments", found, cancellationToken),
            })),
        };
    }

    public static PackageEntry<CreateSlaCalendarRequest> FromPackage(CreateSlaCalendarRequest c) => new(c.Key, c, []);

    public async Task<PackageEntry<CreateSlaPolicyRequest>> FromPackageAsync(CreateSlaPolicyRequest p, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        return new(p.Key, p with { Condition = await FindAsync(p.Condition, "condition", problems, cancellationToken) }, problems);
    }

    public async Task<PackageEntry<CreateApprovalPolicyRequest>> FromPackageAsync(PackageApprovalPolicy p, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        var stages = await MapAsync(p.Stages, async s => new ApprovalStage(
            s.Key, s.Name, s.Source, s.GroupKey, await references.FindPersonAsync(s.Person, $"stage {s.Key}", problems, cancellationToken), s.ApproverGroupSuffix));

        // The API's default, spelled out so it compares equal to a stored policy.
        return new(p.Key, new CreateApprovalPolicyRequest(p.Key, p.Name, p.Description, p.CoreTypeKey ?? "change", p.ChangeType, p.IsActive, stages), problems);
    }

    public async Task<PackageEntry<CreateCatalogItemRequest>> FromPackageAsync(PackageCatalogItem c, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        var tasks = await MapAsync(c.Tasks, async t => new CatalogTask(
            t.Title, t.Description, await references.FindGroupAsync(t.AssignmentGroup, $"task '{t.Title}'", problems, cancellationToken)));
        var item = new SaveCatalogItemRequest(
            c.Name, c.Summary, c.Description, c.Category, c.Icon, c.TypeKey, await references.FindGroupAsync(c.AssignmentGroup, "assignmentGroup", problems, cancellationToken), c.Priority,
            c.ApprovalPolicyKey, c.RequiresJustification, c.Questions, c.Order, c.IsActive, tasks);
        return new(c.Key, new CreateCatalogItemRequest(c.Key, item), problems);
    }

    public async Task<PackageEntry<CreateWorkItemCommandRequest>> FromPackageAsync(CreateWorkItemCommandRequest c, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        return new(c.Key, c with { Patch = await FindAsync(c.Patch, "patch", problems, cancellationToken) ?? [] }, problems);
    }

    public async Task<PackageEntry<CreateCiCommandRequest>> FromPackageAsync(CreateCiCommandRequest c, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        return new(c.Key, c with { Patch = await FindAsync(c.Patch, "patch", problems, cancellationToken) ?? [] }, problems);
    }

    public async Task<PackageEntry<CreateAutomationRuleRequest>> FromPackageAsync(PackageAutomationRule r, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        var number = 0;
        var actions = await MapAsync(r.Actions, async a =>
        {
            var field = $"actions[{number++}]";
            return new AutomationActionDto(
                a.Kind,
                await FindAsync(a.Assignments, field, problems, cancellationToken),
                await references.FindGroupAsync(a.AssignmentGroup, field, problems, cancellationToken),
                await references.FindPersonAsync(a.Assignee, field, problems, cancellationToken),
                a.Status,
                a.TypeKey,
                await references.FindInAsync(a.Title, field, problems, cancellationToken),
                await references.FindInAsync(a.Description, field, problems, cancellationToken),
                a.Priority,
                await FindAsync(a.Ext, field, problems, cancellationToken),
                await references.FindInAsync(a.Body, field, problems, cancellationToken),
                a.Visibility,
                a.Recipients,
                await references.FindInAsync(a.Message, field, problems, cancellationToken),
                await references.FindWebhookAsync(a.Webhook, field, problems, cancellationToken));
        });
        var schedule = r.Schedule is { } s ? s with { Filter = (await FindAsync(s.Filter, "schedule.filter", problems, cancellationToken))! } : null;
        var condition = await FindAsync(r.Condition, "condition", problems, cancellationToken);
        return new(r.Key, new CreateAutomationRuleRequest(r.Key, r.Name, r.TypeKey, r.Triggers, actions ?? [], condition, r.Description, r.IsEnabled, r.Order, schedule), problems);
    }

    private async Task<JsonObject?> NameAsync(JsonObject? json, CancellationToken cancellationToken) => (JsonObject?)await references.NameInAsync(json, cancellationToken);

    private async Task<JsonObject?> FindAsync(JsonObject? json, string field, List<string> problems, CancellationToken cancellationToken) =>
        (JsonObject?)await references.FindInAsync(json, field, problems, cancellationToken);

    /// <summary>Converts one by one, as lookups share a database connection. Null items stay null for the modules to report.</summary>
    private static async Task<IReadOnlyList<TTo>?> MapAsync<TFrom, TTo>(IReadOnlyList<TFrom>? items, Func<TFrom, Task<TTo>> convert)
        where TFrom : class
        where TTo : class
    {
        if (items is null)
        {
            return null;
        }

        var converted = new List<TTo>(items.Count);
        foreach (var item in items)
        {
            converted.Add(item is null ? null! : await convert(item));
        }

        return converted;
    }
}
