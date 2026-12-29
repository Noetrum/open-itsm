using System.Collections.Frozen;
using System.Text.Json.Serialization;

namespace Noetrum.Modules.Metadata.Contracts;

/// <summary>How a built-in type field's value is written and checked.</summary>
/// <remarks>A code vocabulary that may gain values; show fields of unknown kinds read-only.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<CoreFieldKind>))]
public enum CoreFieldKind
{
    /// <summary>A key from the field's value list.</summary>
    Choice,

    /// <summary>A whole number on the field's scale (its <see cref="CoreTypeField.Levels"/>).</summary>
    Level,
    Boolean,
    LongText,

    /// <summary>A person id.</summary>
    Person,
    DateTime,
}

/// <summary>One step of a level scale, such as severity 1 (Critical).</summary>
public sealed record FieldLevel(int Value, string Label);

/// <summary>
/// An ITIL field built into a core work item type and stored as a column. Types derived from the core type have it
/// too; types of other core types don't, and values sent for them are refused.
/// </summary>
/// <param name="Path">The field's name at the record root, e.g. <c>severity</c>.</param>
/// <param name="ListKey">For choices: the admin-editable value list holding the options.</param>
/// <param name="ParentPath">For choices: the field whose value each option's parent key must match (subcategory → category).</param>
/// <param name="RequiredToResolve">Must have a value before the item moves to a Resolved or Closed status.</param>
/// <param name="NotBeforePath">For date-times: a field this one can't be earlier than (planned end → planned start).</param>
public sealed record CoreTypeField(
    string Path,
    string Label,
    CoreFieldKind Kind,
    string? ListKey = null,
    string? ParentPath = null,
    IReadOnlyList<FieldLevel>? Levels = null,
    int? MaxLength = null,
    bool RequiredToResolve = false,
    string? NotBeforePath = null)
{
    /// <summary>
    /// Whether set-fields rules may write the field. Naming a person on a ticket lets them read it, and people who
    /// write rules needn't have access to tickets, so a rule never chooses that person.
    /// </summary>
    public bool IsSettableByRules => Kind != CoreFieldKind.Person;
}

/// <summary>
/// The built-in fields of each core type. They differ by type: only incidents have severity, only problems a root
/// cause, only changes a risk and a planned window. A path means the same thing (and has the same kind) on every type.
/// </summary>
public static class CoreTypeFields
{
    public const string Category = "category";
    public const string Subcategory = "subcategory";
    public const string Channel = "channel";
    public const string Severity = "severity";
    public const string Impact = "impact";
    public const string Urgency = "urgency";
    public const string MajorIncident = "majorIncident";
    public const string ResolutionCode = "resolutionCode";
    public const string ResolutionNotes = "resolutionNotes";
    public const string RequestedForId = "requestedForId";
    public const string DueAt = "dueAt";
    public const string BusinessJustification = "businessJustification";
    public const string RootCause = "rootCause";
    public const string Workaround = "workaround";
    public const string KnownError = "knownError";
    public const string ChangeType = "changeType";
    public const string Risk = "risk";
    public const string PlannedStartAt = "plannedStartAt";
    public const string PlannedEndAt = "plannedEndAt";
    public const string ImplementationPlan = "implementationPlan";
    public const string BackoutPlan = "backoutPlan";
    public const string TestPlan = "testPlan";

    public const int ResolutionNotesMaxLength = 4000;

    /// <summary>Root cause, workaround and the change plans can run long.</summary>
    public const int PlanMaxLength = 8000;

    public static class Lists
    {
        public const string IncidentCategory = "incident_category";
        public const string IncidentSubcategory = "incident_subcategory";
        public const string RequestCategory = "request_category";
        public const string RequestSubcategory = "request_subcategory";
        public const string Channel = "work_item_channel";
        public const string IncidentResolution = "incident_resolution_code";
        public const string RequestFulfilment = "request_fulfilment_code";
        public const string ProblemResolution = "problem_resolution_code";
        public const string ChangeCategory = "change_category";
        public const string ChangeType = "change_type";
        public const string ChangeClosure = "change_closure_code";
    }

    private static readonly FieldLevel[] SeverityLevels = [new(1, "Critical"), new(2, "High"), new(3, "Medium"), new(4, "Low")];

    private static readonly FieldLevel[] ImpactLevels = [new(1, "High"), new(2, "Medium"), new(3, "Low")];

    private static readonly FrozenDictionary<string, IReadOnlyList<CoreTypeField>> ByCoreType =
        new Dictionary<string, IReadOnlyList<CoreTypeField>>(StringComparer.Ordinal)
        {
            ["incident"] =
            [
                new(Category, "Category", CoreFieldKind.Choice, Lists.IncidentCategory),
                new(Subcategory, "Subcategory", CoreFieldKind.Choice, Lists.IncidentSubcategory, ParentPath: Category),
                new(Channel, "Channel", CoreFieldKind.Choice, Lists.Channel),
                new(Severity, "Severity", CoreFieldKind.Level, Levels: SeverityLevels),
                new(Impact, "Impact", CoreFieldKind.Level, Levels: ImpactLevels),
                new(Urgency, "Urgency", CoreFieldKind.Level, Levels: ImpactLevels),
                new(MajorIncident, "Major incident", CoreFieldKind.Boolean),
                new(ResolutionCode, "Resolution code", CoreFieldKind.Choice, Lists.IncidentResolution, RequiredToResolve: true),
                new(ResolutionNotes, "Resolution notes", CoreFieldKind.LongText, MaxLength: ResolutionNotesMaxLength),
            ],
            ["service_request"] =
            [
                new(Category, "Category", CoreFieldKind.Choice, Lists.RequestCategory),
                new(Subcategory, "Subcategory", CoreFieldKind.Choice, Lists.RequestSubcategory, ParentPath: Category),
                new(Channel, "Channel", CoreFieldKind.Choice, Lists.Channel),
                new(Impact, "Impact", CoreFieldKind.Level, Levels: ImpactLevels),
                new(Urgency, "Urgency", CoreFieldKind.Level, Levels: ImpactLevels),
                new(RequestedForId, "Requested for", CoreFieldKind.Person),
                new(DueAt, "Due", CoreFieldKind.DateTime),
                new(BusinessJustification, "Business justification", CoreFieldKind.LongText, MaxLength: ResolutionNotesMaxLength),
                new(ResolutionCode, "Fulfilment code", CoreFieldKind.Choice, Lists.RequestFulfilment, RequiredToResolve: true),
                new(ResolutionNotes, "Fulfilment notes", CoreFieldKind.LongText, MaxLength: ResolutionNotesMaxLength),
            ],
            // Problems share the incident categories, so a problem can be matched to the incidents behind it.
            ["problem"] =
            [
                new(Category, "Category", CoreFieldKind.Choice, Lists.IncidentCategory),
                new(Subcategory, "Subcategory", CoreFieldKind.Choice, Lists.IncidentSubcategory, ParentPath: Category),
                new(Impact, "Impact", CoreFieldKind.Level, Levels: ImpactLevels),
                new(Urgency, "Urgency", CoreFieldKind.Level, Levels: ImpactLevels),
                new(RootCause, "Root cause", CoreFieldKind.LongText, MaxLength: PlanMaxLength),
                new(Workaround, "Workaround", CoreFieldKind.LongText, MaxLength: PlanMaxLength),
                new(KnownError, "Known error", CoreFieldKind.Boolean),
                new(ResolutionCode, "Resolution code", CoreFieldKind.Choice, Lists.ProblemResolution, RequiredToResolve: true),
                new(ResolutionNotes, "Resolution notes", CoreFieldKind.LongText, MaxLength: ResolutionNotesMaxLength),
            ],
            ["change"] =
            [
                new(Category, "Category", CoreFieldKind.Choice, Lists.ChangeCategory),
                new(ChangeType, "Change type", CoreFieldKind.Choice, Lists.ChangeType),
                new(Risk, "Risk", CoreFieldKind.Level, Levels: ImpactLevels),
                new(Impact, "Impact", CoreFieldKind.Level, Levels: ImpactLevels),
                new(PlannedStartAt, "Planned start", CoreFieldKind.DateTime),
                new(PlannedEndAt, "Planned end", CoreFieldKind.DateTime, NotBeforePath: PlannedStartAt),
                new(ImplementationPlan, "Implementation plan", CoreFieldKind.LongText, MaxLength: PlanMaxLength),
                new(BackoutPlan, "Backout plan", CoreFieldKind.LongText, MaxLength: PlanMaxLength),
                new(TestPlan, "Test plan", CoreFieldKind.LongText, MaxLength: PlanMaxLength),
                new(ResolutionCode, "Closure code", CoreFieldKind.Choice, Lists.ChangeClosure, RequiredToResolve: true),
                new(ResolutionNotes, "Closure notes", CoreFieldKind.LongText, MaxLength: ResolutionNotesMaxLength),
            ],
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Every path any core type uses, so a value for a field the type lacks can be told from an unknown key.</summary>
    public static IReadOnlySet<string> AllPaths { get; } =
        ByCoreType.Values.SelectMany(f => f).Select(f => f.Path).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>A path's kind, which is the same on every core type that has it.</summary>
    public static CoreFieldKind KindOf(string path) => ByCoreType.Values.SelectMany(f => f).First(f => f.Path == path).Kind;

    /// <summary>The fields of <paramref name="coreTypeKey"/> (and so of every type derived from it); empty for other types.</summary>
    public static IReadOnlyList<CoreTypeField> For(string coreTypeKey) => ByCoreType.GetValueOrDefault(coreTypeKey, []);

    public static bool TryGet(string coreTypeKey, string path, out CoreTypeField field)
    {
        field = For(coreTypeKey).FirstOrDefault(f => f.Path == path)!;
        return field is not null;
    }

    /// <summary>
    /// The list whose values the values of <paramref name="listKey"/> belong under (subcategories under categories), or
    /// <c>null</c> when the list doesn't depend on another.
    /// </summary>
    public static string? ParentListOf(string listKey) =>
        ListBindings
            .Where(b => b.Field.ListKey == listKey && b.Field.ParentPath is not null)
            .Select(b => TryGet(b.CoreTypeKey, b.Field.ParentPath!, out var parent) ? parent.ListKey : null)
            .FirstOrDefault(k => k is not null);

    /// <summary>Every list a built-in field uses, with the fields that use it, so those lists can't be deleted.</summary>
    public static IEnumerable<(string CoreTypeKey, CoreTypeField Field)> ListBindings =>
        ByCoreType.SelectMany(t => t.Value.Where(f => f.ListKey is not null).Select(f => (t.Key, f)));
}
