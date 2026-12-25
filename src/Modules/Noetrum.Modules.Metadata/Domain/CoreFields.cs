using System.Collections.Frozen;

namespace Noetrum.Modules.Metadata.Domain;

/// <summary>A core (code-defined) column of a base family that before-save rules may set.</summary>
public sealed record CoreField(string Path, FieldType Type);

/// <summary>
/// Core fields each family lets <see cref="RuleKind.SetFields"/> rules write. The owning module
/// re-validates every value a rule produces, exactly as if a caller had sent it. Status is absent on
/// purpose: it only changes through the lifecycle.
/// </summary>
public static class CoreFields
{
    private static readonly FrozenDictionary<BaseFamily, FrozenDictionary<string, CoreField>> Settable =
        new Dictionary<BaseFamily, FrozenDictionary<string, CoreField>>
        {
            [BaseFamily.WorkItem] = new CoreField[]
            {
                new("title", FieldType.Text),
                new("description", FieldType.LongText),
                new("priority", FieldType.WholeNumber),
                new("assignmentGroupId", FieldType.Group),
                new("assigneeId", FieldType.Person),
            }.ToFrozenDictionary(f => f.Path, StringComparer.Ordinal),
            [BaseFamily.ConfigurationItem] = FrozenDictionary<string, CoreField>.Empty,
            [BaseFamily.Record] = FrozenDictionary<string, CoreField>.Empty,
        }.ToFrozenDictionary();

    public static IReadOnlyCollection<CoreField> SettableBy(BaseFamily family) => Settable[family].Values;

    public static bool TryGetSettable(BaseFamily family, string path, out CoreField field) => Settable[family].TryGetValue(path, out field!);
}
