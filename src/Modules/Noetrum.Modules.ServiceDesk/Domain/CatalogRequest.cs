using System.Text.Json.Nodes;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <param name="Value">As answered: text, number, true/false, or a list for multiple choices.</param>
/// <param name="Text">The answer to show, with option labels and people's names as they were.</param>
public sealed record CatalogAnswer(string Key, string Label, CatalogQuestionType Type, JsonNode Value, string Text);

/// <summary>
/// What was requested from the catalog and the answers given, kept with the work item. A copy that never changes:
/// approvers and the fulfilling team see what the requester submitted, whatever happens to the catalog item later.
/// </summary>
public sealed class CatalogRequest(Guid workItemId, Guid catalogItemId, string itemKey, string itemName, Guid? approvalPolicyId, List<CatalogAnswer> answers, DateTimeOffset createdAt)
{
    public Guid WorkItemId { get; private init; } = workItemId;

    public Guid CatalogItemId { get; private init; } = catalogItemId;

    public string ItemKey { get; private init; } = itemKey;

    public string ItemName { get; private init; } = itemName;

    /// <summary>The policy whose approval this request needs before work starts, fixed when it was submitted.</summary>
    public Guid? ApprovalPolicyId { get; private init; } = approvalPolicyId;

    public List<CatalogAnswer> Answers { get; private init; } = answers;

    public DateTimeOffset CreatedAt { get; private init; } = createdAt;
}
