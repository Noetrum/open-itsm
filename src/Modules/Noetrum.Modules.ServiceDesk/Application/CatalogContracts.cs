using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>A catalog item as its managers see it.</summary>
/// <param name="Category">A value key of the <c>catalog_category</c> list.</param>
/// <param name="TypeKey">The service request type its requests are created as.</param>
/// <param name="ApprovalPolicyKey">The service request approval policy its requests need, or null for none.</param>
public sealed record CatalogItemDto(
    string Key,
    string Name,
    string? Summary,
    string? Description,
    string? Category,
    string? Icon,
    string TypeKey,
    GroupRefDto? AssignmentGroup,
    int Priority,
    string? ApprovalPolicyKey,
    bool RequiresJustification,
    IReadOnlyList<CatalogQuestion> Questions,
    IReadOnlyList<CatalogTask> Tasks,
    int Order,
    bool IsActive,
    DateTimeOffset UpdatedAt);

public sealed record VersionedCatalogItem(CatalogItemDto Item, ulong Version);

/// <param name="Tasks">Work to do for each request, in order. Requests already made keep the tasks they were submitted with.</param>
/// <param name="ApprovalPolicyKey">An active service request policy. Changing or removing one an item already has also needs <c>approvals.manage</c>.</param>
public sealed record SaveCatalogItemRequest(
    string Name,
    string? Summary = null,
    string? Description = null,
    string? Category = null,
    string? Icon = null,
    string TypeKey = ApprovalGate.ServiceRequest,
    Guid? AssignmentGroupId = null,
    int Priority = WorkItem.DefaultPriority,
    string? ApprovalPolicyKey = null,
    bool RequiresJustification = false,
    IReadOnlyList<CatalogQuestion>? Questions = null,
    int Order = 0,
    bool IsActive = true,
    IReadOnlyList<CatalogTask>? Tasks = null);

/// <param name="Key">2 to 63 lowercase letters, digits and underscores, starting with a letter. It can't change later.</param>
public sealed record CreateCatalogItemRequest(string Key, SaveCatalogItemRequest Item);

/// <summary>An approval policy a catalog item can name.</summary>
public sealed record CatalogPolicyDto(string Key, string Name, string? Description);

/// <param name="Value">What to send as the answer.</param>
public sealed record CatalogOptionDto(string Value, string Label);

public sealed record CatalogOfferQuestionDto(
    string Key,
    string Label,
    CatalogQuestionType Type,
    bool Required,
    string? Help,
    IReadOnlyList<CatalogOptionDto> Options,
    CatalogShowWhen? ShowWhen);

/// <summary>Something the caller can request.</summary>
/// <param name="CategoryLabel">The category's label, or null when the item has none.</param>
/// <param name="NeedsApproval">Whether someone has to approve a request for it before work starts.</param>
public sealed record CatalogOfferDto(
    string Key,
    string Name,
    string? Summary,
    string? Description,
    string? Category,
    string? CategoryLabel,
    string? Icon,
    bool NeedsApproval,
    bool RequiresJustification,
    IReadOnlyList<CatalogOfferQuestionDto> Questions);

/// <param name="Answers">
/// Answers by question key: text, a whole number, true or false, <c>yyyy-MM-dd</c>, an option's value, or a list of
/// them for multiple choices. Answers to questions that don't apply are ignored.
/// </param>
/// <param name="RequestedForId">Who it is for, when not the caller.</param>
public sealed record SubmitCatalogRequest(JsonObject? Answers = null, Guid? RequestedForId = null, string? BusinessJustification = null);

/// <summary>What was requested from the catalog, as submitted.</summary>
public sealed record CatalogRequestDto(string ItemKey, string ItemName, IReadOnlyList<CatalogAnswerDto> Answers)
{
    internal static CatalogRequestDto From(CatalogRequest r) =>
        new(r.ItemKey, r.ItemName, [.. r.Answers.Select(a => new CatalogAnswerDto(a.Key, a.Label, a.Type, a.Value.DeepClone(), a.Text))]);
}

/// <param name="Value">As answered. A person's id, or their name when typed as text.</param>
/// <param name="Text">The answer to show, with option labels and people's names as they were when submitted.</param>
public sealed record CatalogAnswerDto(string Key, string Label, CatalogQuestionType Type, JsonNode Value, string Text);
