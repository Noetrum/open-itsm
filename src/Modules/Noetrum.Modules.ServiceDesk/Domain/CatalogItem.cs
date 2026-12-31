using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>What kind of answer a catalog question takes.</summary>
/// <remarks>Extensible: clients should tolerate kinds added later.</remarks>
public enum CatalogQuestionType
{
    /// <summary>One line, up to <see cref="CatalogQuestion.TextMaxLength"/> characters.</summary>
    Text = 0,

    /// <summary>Several lines, up to <see cref="CatalogQuestion.LongTextMaxLength"/> characters.</summary>
    LongText = 1,
    WholeNumber = 2,
    YesNo = 3,

    /// <summary>A calendar date, <c>yyyy-MM-dd</c>.</summary>
    Date = 4,

    /// <summary>One of the options.</summary>
    Choice = 5,

    /// <summary>Any of the options.</summary>
    MultiChoice = 6,

    /// <summary>A person's id, or their name as text from people who can't look up the directory.</summary>
    Person = 7,
}

/// <summary>Shows a question only when an earlier one was answered in a certain way.</summary>
/// <param name="Question">The key of an earlier yes/no, choice or multiple-choice question.</param>
/// <param name="AnyOf">Answers that show it: option values, or <c>true</c> or <c>false</c> for a yes/no question.</param>
public sealed record CatalogShowWhen(string Question, IReadOnlyList<string> AnyOf);

/// <param name="Options">For choices: the options, unless they come from <paramref name="ListKey"/>.</param>
/// <param name="ListKey">For choices: the value list whose active values are the options.</param>
public sealed record CatalogQuestion(
    string Key,
    string Label,
    CatalogQuestionType Type,
    bool Required = false,
    string? Help = null,
    IReadOnlyList<string>? Options = null,
    string? ListKey = null,
    CatalogShowWhen? ShowWhen = null)
{
    public const int LabelMaxLength = 200;
    public const int HelpMaxLength = 500;
    public const int OptionMaxLength = 200;
    public const int MaxOptions = 100;
    public const int TextMaxLength = 200;
    public const int LongTextMaxLength = 4000;
}

/// <summary>
/// Something people can request from the portal, such as a laptop or access to an application. It has its own
/// questions, so a new kind of request doesn't need a new work item type. Requesting it creates a service request
/// handled by <see cref="AssignmentGroupId"/>, after approval under <see cref="ApprovalPolicyId"/> if there is one.
/// </summary>
[Audited("servicedesk.catalog_item")]
public sealed class CatalogItem(Guid id, string key, DateTimeOffset createdAt)
{
    public const int KeyMaxLength = 63;
    public const int NameMaxLength = 100;
    public const int SummaryMaxLength = 200;
    public const int DescriptionMaxLength = 4000;
    public const int IconMaxLength = 40;
    public const int MaxQuestions = 30;
    public const int MaxTasks = 20;
    public const int MaxCount = 500;

    public Guid Id { get; private init; } = id;

    public string Key { get; private init; } = key;

    /// <summary>Also the title of requests for it.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>One line shown on the catalog card.</summary>
    public string? Summary { get; set; }

    public string? Description { get; set; }

    /// <summary>A value of the <c>catalog_category</c> list.</summary>
    public string? Category { get; set; }

    /// <summary>The name of an icon for clients to show; one they don't know is ignored.</summary>
    public string? Icon { get; set; }

    /// <summary>The service request type its requests are created as.</summary>
    public string TypeKey { get; set; } = string.Empty;

    public Guid? AssignmentGroupId { get; set; }

    public int Priority { get; set; } = WorkItem.DefaultPriority;

    public Guid? ApprovalPolicyId { get; set; }

    /// <summary>Whether the requester has to say why they need it.</summary>
    public bool RequiresJustification { get; set; }

    public List<CatalogQuestion> Questions { get; set; } = [];

    /// <summary>What has to be done for each request, one after the other.</summary>
    public List<CatalogTask> Tasks { get; set; } = [];

    /// <summary>Position within its category, lowest first.</summary>
    public int Order { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    public DateTimeOffset UpdatedAt { get; set; } = createdAt;

    [AuditIgnore]
    public ulong Version { get; private set; }
}
