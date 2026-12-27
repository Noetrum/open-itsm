using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>What people can request, and requesting it. Everyone who can raise work items sees every active item.</summary>
public sealed partial class CatalogRequestService(
    ServiceDeskDbContext db,
    WorkItemService workItems,
    ICurrentCaller currentCaller,
    ICurrentPerson currentPerson,
    IDirectory directory,
    ITypeCatalog types,
    IValueListReader valueLists,
    ILogger<CatalogRequestService> logger)
{
    private const string PortalChannel = "portal";

    public async Task<IReadOnlyList<CatalogOfferDto>> ListAsync(CancellationToken cancellationToken) =>
        await ToOffersAsync(await db.CatalogItems.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Order).ThenBy(c => c.Name).ToListAsync(cancellationToken), cancellationToken);

    public async Task<CatalogOfferDto?> GetAsync(string key, CancellationToken cancellationToken) =>
        await db.CatalogItems.AsNoTracking().SingleOrDefaultAsync(c => c.Key == key && c.IsActive, cancellationToken) is { } item
            ? (await ToOffersAsync([item], cancellationToken))[0]
            : null;

    /// <summary>
    /// Creates the service request, with its answers and, when the item needs approval, the approval: all saved
    /// together, so a request that needs approval never exists without one having been asked for.
    /// </summary>
    public async Task<WorkItemResult<VersionedWorkItem>> SubmitAsync(string key, SubmitCatalogRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var item = await db.CatalogItems.AsNoTracking().SingleOrDefaultAsync(c => c.Key == key && c.IsActive, cancellationToken);
        if (item is null)
        {
            return WorkItemError.Missing($"Catalog item '{key}' does not exist or can't be requested now.");
        }

        if (await currentPerson.GetAsync(cancellationToken) is not { } me)
        {
            return WorkItemError.Forbidden("The caller has no person record.");
        }

        var policy = item.ApprovalPolicyId is { } policyId ? await db.ApprovalPolicies.AsNoTracking().SingleAsync(p => p.Id == policyId, cancellationToken) : null;
        var offer = (await ToOffersAsync([item], cancellationToken))[0];
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var answers = await ResolvePeopleAsync(CatalogForm.Read(offer.Questions, request.Answers ?? [], errors), errors, cancellationToken);

        var justification = string.IsNullOrWhiteSpace(request.BusinessJustification) ? null : request.BusinessJustification.Trim();
        if (item.RequiresJustification && justification is null)
        {
            errors["businessJustification"] = ["Say why you need this."];
        }

        var itil = new JsonObject
        {
            [CoreTypeFields.RequestedForId] = request.RequestedForId?.ToString(),
            [CoreTypeFields.BusinessJustification] = justification,
        };
        var channel = me.Kind == PersonKind.Service ? "api" : PortalChannel;
        var channels = await types.GetCoreChoicesAsync(item.TypeKey, CoreTypeFields.Channel, cancellationToken) ?? [];
        var created = await workItems.CreateCoreAsync(
            new WorkItemService.NewWorkItem(item.TypeKey, item.Name, Description: null, item.Priority, me.Id, me.Id, item.AssignmentGroupId, AssigneeId: null, Ext: null)
            {
                Itil = itil,
                DefaultChannel = channels.Contains(channel, StringComparer.Ordinal) ? channel : null,
                Catalog = new WorkItemService.NewCatalogRequest(item, answers, policy),
            },
            errors,
            cause: null,
            cancellationToken);
        if (created.Value is { } saved)
        {
            LogSubmitted(logger, key, saved.Item.Id, policy?.Key);
        }

        return created;
    }

    /// <summary>
    /// Puts names to people answered by id. Only callers who may look up the directory can name someone by id;
    /// others type a name, which is kept as text.
    /// </summary>
    private async Task<List<CatalogAnswer>> ResolvePeopleAsync(List<CatalogAnswer> answers, Dictionary<string, List<string>> errors, CancellationToken cancellationToken)
    {
        var ids = answers.Where(a => a.Type == CatalogQuestionType.Person).Select(a => Guid.TryParse(a.Text, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0)
        {
            return answers;
        }

        var mayLookUp = (await currentCaller.GetAsync(cancellationToken)).Permissions.Has(CorePermissions.PeopleRead);
        var people = mayLookUp ? await directory.GetPeopleAsync(ids, cancellationToken) : new Dictionary<Guid, PersonInfo>();
        return [.. answers.Select(a =>
        {
            if (a.Type != CatalogQuestionType.Person || !Guid.TryParse(a.Text, out var id))
            {
                return a;
            }

            if (people.TryGetValue(id, out var person) && person.IsActive && person.Kind == PersonKind.Person)
            {
                return a with { Text = person.DisplayName };
            }

            errors[CatalogForm.Path(a.Key)] = [$"{a.Label} must be an active person."];
            return a;
        })];
    }

    private async Task<List<CatalogOfferDto>> ToOffersAsync(List<CatalogItem> items, CancellationToken cancellationToken)
    {
        var categories = (await valueLists.GetValuesAsync(ReservedLists.CatalogCategory, cancellationToken) ?? []).ToDictionary(v => v.Key, v => v.Label, StringComparer.Ordinal);
        var lists = new Dictionary<string, IReadOnlyList<CatalogOptionDto>>(StringComparer.Ordinal);
        foreach (var listKey in items.SelectMany(c => c.Questions).Select(q => q.ListKey).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            lists[listKey] = [.. (await valueLists.GetValuesAsync(listKey, cancellationToken) ?? []).Where(v => v.IsActive).Select(v => new CatalogOptionDto(v.Key, v.Label))];
        }

        return [.. items.Select(c => new CatalogOfferDto(
            c.Key, c.Name, c.Summary, c.Description, c.Category, c.Category is null ? null : categories.GetValueOrDefault(c.Category, c.Category), c.Icon,
            c.ApprovalPolicyId is not null, c.RequiresJustification,
            [.. c.Questions.Select(q => new CatalogOfferQuestionDto(q.Key, q.Label, q.Type, q.Required, q.Help,
                q.ListKey is { } list ? lists[list] : [.. (q.Options ?? []).Select(o => new CatalogOptionDto(o, o))], q.ShowWhen))]))];
    }

    [LoggerMessage(EventId = 4370, Level = LogLevel.Information, Message = "Catalog item {Key} requested as work item {WorkItemId} (approval policy: {PolicyKey})")]
    private static partial void LogSubmitted(ILogger logger, string key, Guid workItemId, string? policyKey);
}
