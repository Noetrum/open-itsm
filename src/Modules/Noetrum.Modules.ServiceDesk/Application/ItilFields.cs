using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Moves the built-in ITIL fields between work items and the record JSON that Metadata validates. This module only
/// checks a value's JSON shape (so it fits the column); Metadata checks the rest: list values, scales, and that the
/// item's core type has the field at all.
/// </summary>
internal static class ItilFields
{
    private static readonly Dictionary<string, CoreFieldKind> Kinds =
        CoreTypeFields.AllPaths.ToDictionary(path => path, CoreTypeFields.KindOf, StringComparer.Ordinal);

    public static IReadOnlyCollection<string> Paths => CoreTypeFields.AllPaths;

    public static bool IsItilPath(string path) => Kinds.ContainsKey(path);

    public static void AddTo(JsonObject record, WorkItem w)
    {
        record[CoreTypeFields.Category] = w.Category;
        record[CoreTypeFields.Subcategory] = w.Subcategory;
        record[CoreTypeFields.Channel] = w.Channel;
        record[CoreTypeFields.Severity] = w.Severity;
        record[CoreTypeFields.Impact] = w.Impact;
        record[CoreTypeFields.Urgency] = w.Urgency;
        record[CoreTypeFields.MajorIncident] = w.MajorIncident;
        record[CoreTypeFields.ResolutionCode] = w.ResolutionCode;
        record[CoreTypeFields.ResolutionNotes] = w.ResolutionNotes;
        record[CoreTypeFields.RequestedForId] = w.RequestedForId?.ToString();
        record[CoreTypeFields.DueAt] = Iso(w.DueAt);
        record[CoreTypeFields.BusinessJustification] = w.BusinessJustification;
        record[CoreTypeFields.RootCause] = w.RootCause;
        record[CoreTypeFields.Workaround] = w.Workaround;
        record[CoreTypeFields.KnownError] = w.KnownError;
        record[CoreTypeFields.ChangeType] = w.ChangeType;
        record[CoreTypeFields.Risk] = w.Risk;
        record[CoreTypeFields.PlannedStartAt] = Iso(w.PlannedStartAt);
        record[CoreTypeFields.PlannedEndAt] = Iso(w.PlannedEndAt);
        record[CoreTypeFields.ImplementationPlan] = w.ImplementationPlan;
        record[CoreTypeFields.BackoutPlan] = w.BackoutPlan;
        record[CoreTypeFields.TestPlan] = w.TestPlan;
    }

    private static string? Iso(DateTimeOffset? at) => at?.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>Checks that <paramref name="value"/> has the JSON shape of <paramref name="path"/>; null always fits (it clears the field).</summary>
    public static string? ShapeError(string path, JsonNode? value)
    {
        if (value is null)
        {
            return null;
        }

        var kind = value.GetValueKind();
        return Kinds[path] switch
        {
            CoreFieldKind.Choice or CoreFieldKind.LongText => kind == JsonValueKind.String ? null : "must be text",
            CoreFieldKind.Level => kind == JsonValueKind.Number && value.AsValue().TryGetValue<int>(out _) ? null : "must be a whole number",
            CoreFieldKind.Boolean => kind is JsonValueKind.True or JsonValueKind.False ? null : "must be true or false",
            CoreFieldKind.Person => kind == JsonValueKind.String && Guid.TryParse(value.GetValue<string>(), out _) ? null : "must be a person id",
            CoreFieldKind.DateTime => kind == JsonValueKind.String
                && DateTimeOffset.TryParse(value.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? null : "must be a date and time",
            _ => "has an unsupported type",
        };
    }

    /// <summary>
    /// Writes the record's values onto the item. Only call with a record whose values passed <see cref="ShapeError"/>
    /// (Metadata's validation guarantees it for a prepared record).
    /// </summary>
    public static void ApplyFrom(JsonObject record, WorkItem w)
    {
        w.SetClassification(Text(record, CoreTypeFields.Category), Text(record, CoreTypeFields.Subcategory), Text(record, CoreTypeFields.Channel));
        w.SetImpact(
            record[CoreTypeFields.Severity]?.GetValue<int>(),
            record[CoreTypeFields.Impact]?.GetValue<int>(),
            record[CoreTypeFields.Urgency]?.GetValue<int>(),
            record[CoreTypeFields.MajorIncident]?.GetValue<bool>());
        w.SetResolution(Text(record, CoreTypeFields.ResolutionCode), Text(record, CoreTypeFields.ResolutionNotes));
        w.SetRequest(
            Text(record, CoreTypeFields.RequestedForId) is { } person ? Guid.Parse(person) : null,
            Instant(record, CoreTypeFields.DueAt),
            Text(record, CoreTypeFields.BusinessJustification));
        w.SetProblem(Text(record, CoreTypeFields.RootCause), Text(record, CoreTypeFields.Workaround), record[CoreTypeFields.KnownError]?.GetValue<bool>());
        w.SetChange(
            Text(record, CoreTypeFields.ChangeType),
            record[CoreTypeFields.Risk]?.GetValue<int>(),
            Instant(record, CoreTypeFields.PlannedStartAt),
            Instant(record, CoreTypeFields.PlannedEndAt));
        w.SetChangePlans(Text(record, CoreTypeFields.ImplementationPlan), Text(record, CoreTypeFields.BackoutPlan), Text(record, CoreTypeFields.TestPlan));
    }

    private static DateTimeOffset? Instant(JsonObject record, string path) =>
        Text(record, path) is { } at ? DateTimeOffset.Parse(at, CultureInfo.InvariantCulture).ToUniversalTime() : null;

    /// <summary>The fields the type needs before it may be resolved, that are still empty.</summary>
    public static IReadOnlyList<CoreTypeField> MissingToResolve(WorkItem w)
    {
        var record = new JsonObject();
        AddTo(record, w);
        return [.. CoreTypeFields.For(w.CoreTypeKey).Where(f => f.RequiredToResolve && record[f.Path] is null)];
    }

    // Blank text is stored as null so "cleared" has one representation.
    private static string? Text(JsonObject record, string path) =>
        record[path]?.GetValue<string>() is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
}
