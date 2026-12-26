using System.Text.Json;
using System.Text.Json.Nodes;
using Noetrum.Expressions;
using Noetrum.Expressions.Queries;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// The JSON Logic <c>filter</c> accepted by the work item list. Only the fields mapped here can be
/// queried. The filter is combined with row-level security, so it can only narrow results.
/// </summary>
public static class WorkItemFilter
{
    public const int MaxLength = 4096;

    public static readonly FieldMap<WorkItem> Fields = new FieldMap<WorkItem>()
        .Map("typeKey", w => w.TypeKey)
        .Map("coreTypeKey", w => w.CoreTypeKey)
        .Map("title", w => w.Title)
        .Map("status", w => w.Status)
        .Map("stateCategory", w => w.StateCategory)
        .Map("priority", w => w.Priority)
        .Map("requesterId", w => w.RequesterId)
        .Map("createdById", w => w.CreatedById)
        .Map("assigneeId", w => w.AssigneeId)
        .Map("assignmentGroupId", w => w.AssignmentGroupId)
        .Map("createdAt", w => w.CreatedAt)
        .Map("updatedAt", w => w.UpdatedAt)
        .Map("resolvedAt", w => w.ResolvedAt)
        .Map("closedAt", w => w.ClosedAt)
        .Map("category", w => w.Category)
        .Map("subcategory", w => w.Subcategory)
        .Map("channel", w => w.Channel)
        .Map("severity", w => w.Severity)
        .Map("impact", w => w.Impact)
        .Map("urgency", w => w.Urgency)
        .Map("majorIncident", w => w.MajorIncident)
        .Map("resolutionCode", w => w.ResolutionCode)
        .Map("requestedForId", w => w.RequestedForId)
        .Map("dueAt", w => w.DueAt)
        .Map("knownError", w => w.KnownError)
        .Map("changeType", w => w.ChangeType)
        .Map("risk", w => w.Risk)
        .Map("plannedStartAt", w => w.PlannedStartAt)
        .Map("plannedEndAt", w => w.PlannedEndAt);

    /// <param name="now">What relative times (<c>ago</c>, <c>fromNow</c>) are relative to.</param>
    public static bool TryParse(string filter, DateTimeOffset now, out System.Linq.Expressions.Expression<Func<WorkItem, bool>>? predicate, out string? error)
    {
        predicate = null;
        if (filter.Length > MaxLength)
        {
            error = $"Filter must be at most {MaxLength} characters.";
            return false;
        }

        JsonNode? rule;
        try
        {
            rule = JsonNode.Parse(filter);
        }
        catch (JsonException)
        {
            error = "Filter must be a JSON Logic expression.";
            return false;
        }

        try
        {
            predicate = JsonLogicQueryTranslator.ToPredicate(rule, Fields, now);
            error = null;
            return true;
        }
        catch (JsonLogicException ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
