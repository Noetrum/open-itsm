using System.Globalization;
using Noetrum.Expressions.Queries;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.Metadata.Domain;

namespace Noetrum.Modules.Metadata.Application;

internal sealed class SearchFieldCatalog(TypeRegistry registry) : ISearchFieldCatalog
{
    public async Task<IReadOnlyList<SearchField>> ListAsync(BaseFamily family, CancellationToken cancellationToken)
    {
        var hierarchy = await registry.GetAsync(cancellationToken);
        var types = hierarchy.Types.Where(t => t.Family == family).ToList();
        var fields = new List<SearchField>
        {
            new("typeKey", SearchFieldKind.Choice, ["type"], [.. types.Select(t => new SearchChoice(t.Key, t.Name, hierarchy.SelfAndDescendants(t.Key)))]),
        };

        foreach (var type in types)
        {
            if (!hierarchy.TryResolve(type.Key, out var resolved))
            {
                continue;
            }

            if (resolved.Lifecycle is { } lifecycle)
            {
                fields.Add(new SearchField("status", SearchFieldKind.Choice, ["status"], Choices(lifecycle.Statuses.Values)));
            }

            fields.AddRange(resolved.CoreFields.Select(f => new SearchField(
                f.Path, KindOf(f.Kind), [f.Path, f.Label],
                f.Levels is { } levels
                    ? [.. levels.Select(l => new SearchChoice(l.Value.ToString(CultureInfo.InvariantCulture), l.Label))]
                    : Choices(resolved.ChoicesFor(f)))));
            fields.AddRange(resolved.Fields.Where(f => f.FieldType != FieldType.Reference).Select(f => new SearchField(
                $"ext.{f.Key}", KindOf(f.FieldType), [f.Key, f.Label, $"ext.{f.Key}"],
                f.FieldType is FieldType.Choice or FieldType.MultiChoice ? Choices(resolved.ChoicesFor(f)) : [])));
        }

        // Derived types repeat what they inherit. One field stands for all, with every name and choice it has anywhere.
        return
        [
            .. fields.GroupBy(f => (f.Path, f.Kind)).Select(same => new SearchField(
                same.Key.Path,
                same.Key.Kind,
                [.. same.SelectMany(f => f.Names).Distinct(StringComparer.Ordinal)],
                same.Key.Path == "typeKey" ? same.First().Choices : [.. same.SelectMany(f => f.Choices).DistinctBy(c => (c.Key, c.Label))])),
        ];
    }

    private static SearchChoice[] Choices(IEnumerable<ListValue> values) => [.. values.Select(v => new SearchChoice(v.Key, v.Label))];

    private static SearchFieldKind KindOf(CoreFieldKind kind) => kind switch
    {
        CoreFieldKind.Choice => SearchFieldKind.Choice,
        CoreFieldKind.Level => SearchFieldKind.Number,
        CoreFieldKind.Boolean => SearchFieldKind.Boolean,
        CoreFieldKind.Person => SearchFieldKind.Person,
        CoreFieldKind.DateTime => SearchFieldKind.DateTime,
        _ => SearchFieldKind.Text,
    };

    private static SearchFieldKind KindOf(FieldType type) => type switch
    {
        FieldType.Choice => SearchFieldKind.Choice,
        FieldType.MultiChoice => SearchFieldKind.MultiChoice,
        FieldType.WholeNumber or FieldType.Number => SearchFieldKind.Number,
        FieldType.Boolean => SearchFieldKind.Boolean,
        FieldType.Date => SearchFieldKind.Date,
        FieldType.DateTime => SearchFieldKind.DateTime,
        FieldType.Person => SearchFieldKind.Person,
        FieldType.Group => SearchFieldKind.Group,
        _ => SearchFieldKind.Text,
    };
}
