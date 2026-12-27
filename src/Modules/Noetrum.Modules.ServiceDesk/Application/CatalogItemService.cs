using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Manages catalog items (<c>catalog.manage</c>). An item decides whether requests for it need approval, so changing or
/// removing the policy of one that has it also needs <c>approvals.manage</c>: maintaining the catalog isn't enough to
/// take an approval away from an item, by editing it or by deleting it and creating it again. Integrations never can, as
/// with the policies themselves.
/// </summary>
public sealed partial class CatalogItemService(
    ServiceDeskDbContext db,
    ICurrentCaller currentCaller,
    IDirectory directory,
    ITypeCatalog types,
    IValueListReader valueLists,
    TimeProvider timeProvider,
    ILogger<CatalogItemService> logger)
{
    public const int MaxOrder = 10_000;

    public async Task<IReadOnlyList<CatalogItemDto>> ListAsync(CancellationToken cancellationToken) =>
        await ToDtosAsync(await db.CatalogItems.AsNoTracking().OrderBy(c => c.Category).ThenBy(c => c.Order).ThenBy(c => c.Name).ToListAsync(cancellationToken), cancellationToken);

    public async Task<VersionedCatalogItem?> GetAsync(string key, CancellationToken cancellationToken) =>
        await db.CatalogItems.AsNoTracking().SingleOrDefaultAsync(c => c.Key == key, cancellationToken) is { } item
            ? await VersionedAsync(item, cancellationToken)
            : null;

    /// <summary>The policies an item can name, for people who may not manage policies.</summary>
    public async Task<IReadOnlyList<CatalogPolicyDto>> ListPoliciesAsync(CancellationToken cancellationToken) =>
        await db.ApprovalPolicies.AsNoTracking()
            .Where(p => p.IsActive && p.CoreTypeKey == ApprovalGate.ServiceRequest)
            .OrderBy(p => p.Name)
            .Select(p => new CatalogPolicyDto(p.Key, p.Name, p.Description))
            .ToListAsync(cancellationToken);

    public async Task<WorkItemResult<VersionedCatalogItem>> CreateAsync(CreateCatalogItemRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (request.Key is null || !KeyPattern().IsMatch(request.Key))
        {
            errors["key"] = ["Use 2 to 63 lowercase letters, digits and underscores, starting with a letter."];
        }

        if (request.Item is null)
        {
            errors["item"] = ["The item is required."];
            return WorkItemError.Invalid(errors);
        }

        var policyId = await ValidateAsync(request.Item, current: null, errors, cancellationToken);
        if (errors.Count > 0)
        {
            return WorkItemError.Invalid(errors);
        }

        // Concurrent creates could pass this together and overshoot by a few; the cap only bounds what's listed.
        if (await db.CatalogItems.CountAsync(cancellationToken) >= CatalogItem.MaxCount)
        {
            return WorkItemError.Conflict($"There can be at most {CatalogItem.MaxCount} catalog items. Delete one first.");
        }

        var now = timeProvider.GetUtcNow();
        var item = new CatalogItem(OrderedIds.Next(now), request.Key!, now);
        Apply(item, request.Item, policyId, now);
        db.CatalogItems.Add(item);
        if (await SaveAsync(item.Key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogCreated(logger, item.Key, item.TypeKey, item.ApprovalPolicyId is not null);
        return await VersionedAsync(item, cancellationToken);
    }

    public async Task<WorkItemResult<VersionedCatalogItem>> UpdateAsync(string key, SaveCatalogItemRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (item, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var policyId = await ValidateAsync(request, item, errors, cancellationToken);
        if (errors.Count > 0)
        {
            return WorkItemError.Invalid(errors);
        }

        if (item!.ApprovalPolicyId is not null && policyId != item.ApprovalPolicyId && !await MayRemovePolicyAsync(cancellationToken))
        {
            LogPolicyChangeDenied(logger, key);
            return WorkItemError.Forbidden("Changing or removing an item's approval policy also needs the approvals.manage permission, held by a person.");
        }

        Apply(item, request, policyId, timeProvider.GetUtcNow());
        if (await SaveAsync(key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogUpdated(logger, key, item.TypeKey, item.IsActive, item.ApprovalPolicyId is not null);
        return await VersionedAsync(item, cancellationToken);
    }

    /// <summary>Deletes an item. Requests already made keep their answers and the approval they need.</summary>
    public async Task<WorkItemError?> DeleteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        var (item, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (item!.ApprovalPolicyId is not null && !await MayRemovePolicyAsync(cancellationToken))
        {
            LogPolicyChangeDenied(logger, key);
            return WorkItemError.Forbidden("Deleting an item that needs approval also needs the approvals.manage permission, held by a person. You can stop offering it instead.");
        }

        db.CatalogItems.Remove(item);
        if (await SaveAsync(key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogDeleted(logger, key);
        return null;
    }

    private async Task<bool> MayRemovePolicyAsync(CancellationToken cancellationToken)
    {
        var caller = await currentCaller.GetAsync(cancellationToken);
        return !caller.IsServicePrincipal && caller.Permissions.Has(CorePermissions.ApprovalsManage);
    }

    private static void Apply(CatalogItem item, SaveCatalogItemRequest r, Guid? policyId, DateTimeOffset now)
    {
        item.Name = r.Name.Trim();
        item.Summary = NullIfBlank(r.Summary);
        item.Description = NullIfBlank(r.Description);
        item.Category = NullIfBlank(r.Category);
        item.Icon = NullIfBlank(r.Icon);
        item.TypeKey = r.TypeKey;
        item.AssignmentGroupId = r.AssignmentGroupId;
        item.Priority = r.Priority;
        item.ApprovalPolicyId = policyId;
        item.RequiresJustification = r.RequiresJustification;
        item.Questions = [.. (r.Questions ?? []).Select(CatalogForm.Normalize)];
        item.Tasks = [.. (r.Tasks ?? []).Select(t => new CatalogTask(t.Title.Trim(), NullIfBlank(t.Description), t.AssignmentGroupId))];
        item.Order = r.Order;
        item.IsActive = r.IsActive;
        item.UpdatedAt = now;
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Checks everything the item refers to and returns the id of the policy it names.</summary>
    private async Task<Guid?> ValidateAsync(SaveCatalogItemRequest r, CatalogItem? current, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > CatalogItem.NameMaxLength || r.Name.Any(char.IsControl))
        {
            errors["name"] = [$"A name of at most {CatalogItem.NameMaxLength} characters, on one line, is required."];
        }

        CheckText(r.Summary, CatalogItem.SummaryMaxLength, multiline: false, "summary", errors);
        CheckText(r.Description, CatalogItem.DescriptionMaxLength, multiline: true, "description", errors);
        if (NullIfBlank(r.Icon) is { } icon && (icon.Length > CatalogItem.IconMaxLength || !IconPattern().IsMatch(icon)))
        {
            errors["icon"] = ["Use an icon name of lowercase letters, digits and hyphens."];
        }

        if (r.Priority is < WorkItem.MinPriority or > WorkItem.MaxPriority)
        {
            errors["priority"] = [$"Priority must be between {WorkItem.MinPriority} and {WorkItem.MaxPriority}."];
        }

        if (r.Order is < 0 or > MaxOrder)
        {
            errors["order"] = [$"Order must be between 0 and {MaxOrder}."];
        }

        if (!(await types.ListTypesAsync(cancellationToken)).Any(t => t.Key == r.TypeKey && !t.IsAbstract && t.CoreTypeKey == ApprovalGate.ServiceRequest))
        {
            errors["typeKey"] = ["Choose service_request or a type derived from it."];
        }

        // An unchanged category stays valid after an administrator deactivates it.
        if (NullIfBlank(r.Category) is { } category && category != current?.Category
            && (await valueLists.GetValuesAsync(ReservedLists.CatalogCategory, cancellationToken) ?? []).All(v => !v.IsActive || v.Key != category))
        {
            errors["category"] = [$"Choose an active value of the {ReservedLists.CatalogCategory} list."];
        }

        if (r.AssignmentGroupId is { } group && !(await directory.GetGroupsAsync([group], cancellationToken)).ContainsKey(group))
        {
            errors["assignmentGroupId"] = ["The group doesn't exist."];
        }

        var questions = r.Questions ?? [];
        CatalogForm.CheckQuestions(questions, errors);
        for (var i = 0; i < Math.Min(questions.Count, CatalogItem.MaxQuestions); i++)
        {
            if (questions[i]?.ListKey is { } listKey && await valueLists.GetValuesAsync(listKey, cancellationToken) is null)
            {
                errors.TryAdd($"questions[{i}]", [$"The value list '{listKey}' doesn't exist."]);
            }
        }

        await CheckTasksAsync(r.Tasks ?? [], errors, cancellationToken);
        return await PolicyIdAsync(NullIfBlank(r.ApprovalPolicyKey), errors, cancellationToken);
    }

    private async Task CheckTasksAsync(IReadOnlyList<CatalogTask?> tasks, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        if (tasks.Count > CatalogItem.MaxTasks)
        {
            errors["tasks"] = [$"At most {CatalogItem.MaxTasks} tasks."];
            return;
        }

        var groups = await directory.GetGroupsAsync([.. tasks.Select(t => t?.AssignmentGroupId).OfType<Guid>().Distinct()], cancellationToken);
        for (var i = 0; i < tasks.Count; i++)
        {
            var task = tasks[i];
            if (string.IsNullOrWhiteSpace(task?.Title))
            {
                errors[$"tasks[{i}]"] = ["Say what has to be done."];
                continue;
            }

            CheckText(task.Title, CatalogTask.TitleMaxLength, multiline: false, $"tasks[{i}].title", errors);
            CheckText(task.Description, CatalogTask.DescriptionMaxLength, multiline: true, $"tasks[{i}].description", errors);
            if (task.AssignmentGroupId is { } group && !groups.ContainsKey(group))
            {
                errors[$"tasks[{i}].assignmentGroupId"] = ["The group doesn't exist."];
            }
        }
    }

    private async Task<Guid?> PolicyIdAsync(string? key, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        if (key is null)
        {
            return null;
        }

        var id = !KeyPattern().IsMatch(key) ? null : await db.ApprovalPolicies.Where(p => p.Key == key && p.IsActive && p.CoreTypeKey == ApprovalGate.ServiceRequest).Select(p => (Guid?)p.Id).SingleOrDefaultAsync(cancellationToken);
        if (id is null)
        {
            errors["approvalPolicyKey"] = ["Choose an active approval policy for service requests."];
        }

        return id;
    }

    private static void CheckText(string? text, int max, bool multiline, string field, Dictionary<string, string[]> errors)
    {
        if (text is not null && (text.Trim().Length > max || CatalogForm.HasControlCharacters(text, multiline)))
        {
            errors[field] = [$"At most {max} characters{(multiline ? "" : ", on one line")}, without control characters."];
        }
    }

    private async Task<(CatalogItem? Item, WorkItemError? Error)> FindForWriteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return (null, WorkItemError.PreconditionRequired);
        }

        var item = await db.CatalogItems.SingleOrDefaultAsync(c => c.Key == key, cancellationToken);
        if (item is null)
        {
            return (null, WorkItemError.Missing($"Catalog item '{key}' does not exist."));
        }

        return EntityTag.TryParse(ifMatch, out var expected) && expected == item.Version ? (item, null) : (null, WorkItemError.PreconditionFailed);
    }

    private async Task<WorkItemError?> SaveAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return WorkItemError.PreconditionFailed;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation } violation)
        {
            db.ChangeTracker.Clear();
            return WorkItemError.Conflict(violation.SqlState == PostgresErrorCodes.UniqueViolation
                ? $"A catalog item with key '{key}' already exists."
                : "The approval policy was deleted a moment ago. Choose another.");
        }
    }

    private async Task<VersionedCatalogItem> VersionedAsync(CatalogItem item, CancellationToken cancellationToken) =>
        new((await ToDtosAsync([item], cancellationToken))[0], item.Version);

    private async Task<IReadOnlyList<CatalogItemDto>> ToDtosAsync(List<CatalogItem> items, CancellationToken cancellationToken)
    {
        var groups = await directory.GetGroupsAsync([.. items.Select(c => c.AssignmentGroupId).OfType<Guid>().Distinct()], cancellationToken);
        var policyIds = items.Select(c => c.ApprovalPolicyId).OfType<Guid>().Distinct().ToList();
        var policies = await db.ApprovalPolicies.AsNoTracking().Where(p => policyIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Key, cancellationToken);
        return [.. items.Select(c => new CatalogItemDto(
            c.Key, c.Name, c.Summary, c.Description, c.Category, c.Icon, c.TypeKey,
            c.AssignmentGroupId is { } g ? groups.TryGetValue(g, out var info) ? new GroupRefDto(g, info.Key, info.Name) : new GroupRefDto(g, "unknown", "Unknown group") : null,
            c.Priority, c.ApprovalPolicyId is { } p ? policies.GetValueOrDefault(p) : null, c.RequiresJustification, c.Questions, c.Tasks, c.Order, c.IsActive, c.UpdatedAt))];
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{1,62}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^[a-z][a-z0-9-]*$")]
    private static partial Regex IconPattern();

    [LoggerMessage(EventId = 4360, Level = LogLevel.Information, Message = "Created catalog item {Key} for type {TypeKey} (needs approval: {NeedsApproval})")]
    private static partial void LogCreated(ILogger logger, string key, string typeKey, bool needsApproval);

    [LoggerMessage(EventId = 4361, Level = LogLevel.Information, Message = "Updated catalog item {Key} for type {TypeKey} (active: {IsActive}, needs approval: {NeedsApproval})")]
    private static partial void LogUpdated(ILogger logger, string key, string typeKey, bool isActive, bool needsApproval);

    [LoggerMessage(EventId = 4362, Level = LogLevel.Information, Message = "Deleted catalog item {Key}")]
    private static partial void LogDeleted(ILogger logger, string key);

    [LoggerMessage(EventId = 4363, Level = LogLevel.Warning, Message = "Denied a change to the approval policy of catalog item {Key}: the caller can't manage approvals")]
    private static partial void LogPolicyChangeDenied(ILogger logger, string key);
}
