using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Noetrum.Persistence.BulkRuns;

/// <summary>What an edit changed, and the edit that puts it back.</summary>
/// <param name="Patch">A JSON Merge Patch with the earlier values of the fields that still have what the run gave them.</param>
/// <param name="ChangedSince">The paths of fields that were given another value since, which are left alone.</param>
public sealed record UndoPatch(JsonObject Patch, IReadOnlyList<string> ChangedSince)
{
    /// <summary>What to tell people about the fields left alone; null when there are none.</summary>
    public string? Note => ChangedSince.Count == 0 ? null : $"Changed again since, so left as it is: {string.Join(", ", ChangedSince.Select(FieldChanges.Words))}.";
}

/// <summary>
/// Compares records (core fields at the root, extension fields under <c>ext</c>) field by field. Extension fields are
/// compared one by one, so undoing one doesn't touch the others.
/// </summary>
public static class FieldChanges
{
    private const string Ext = "ext";
    private const string ExtPrefix = "ext.";

    /// <summary>The fields among <paramref name="fields"/> that differ, with both values; null when none do.</summary>
    /// <param name="together">Fields that only make sense as a pair, such as a group and its member: when one changed, both are kept.</param>
    public static (JsonObject Before, JsonObject After)? Between(
        JsonObject previous, JsonObject current, IReadOnlyCollection<string> fields, IReadOnlyCollection<string> together)
    {
        var (was, now) = (Flatten(previous, fields), Flatten(current, fields));
        var changed = was.Keys.Union(now.Keys, StringComparer.Ordinal).Where(path => !Same(was.GetValueOrDefault(path), now.GetValueOrDefault(path))).ToHashSet(StringComparer.Ordinal);
        if (changed.Count == 0)
        {
            return null;
        }

        if (changed.Overlaps(together))
        {
            changed.UnionWith(together);
        }

        var (before, after) = (new JsonObject(), new JsonObject());
        foreach (var path in changed.Order(StringComparer.Ordinal))
        {
            before[path] = was.GetValueOrDefault(path)?.DeepClone();
            after[path] = now.GetValueOrDefault(path)?.DeepClone();
        }

        return (before, after);
    }

    /// <summary>The edit that puts an item, as it is now, back to how it was before the run.</summary>
    /// <param name="together">As for <see cref="Between"/>: when one of them changed since, neither is put back.</param>
    public static UndoPatch Undo(JsonObject before, JsonObject after, JsonObject current, IReadOnlyCollection<string> together)
    {
        var patch = new JsonObject();
        var changedSince = new List<string>();
        foreach (var unit in after.Select(p => p.Key).GroupBy(path => together.Contains(path) ? string.Empty : path, StringComparer.Ordinal).Select(g => g.ToList()))
        {
            if (unit.TrueForAll(path => Same(Read(current, path), before[path])))
            {
                continue;
            }

            if (unit.TrueForAll(path => Same(Read(current, path), after[path])))
            {
                unit.ForEach(path => Write(patch, path, before[path]));
            }
            else
            {
                changedSince.AddRange(unit.Where(path => !Same(Read(current, path), after[path])));
            }
        }

        return new UndoPatch(patch, changedSince);
    }

    /// <summary>"assignment group" for <c>assignmentGroupId</c>, "rack unit" for <c>ext.rack_unit</c>.</summary>
    internal static string Words(string path)
    {
        var name = path.StartsWith(ExtPrefix, StringComparison.Ordinal) ? path[ExtPrefix.Length..] : path;
        name = name.Length > 2 && name.EndsWith("Id", StringComparison.Ordinal) ? name[..^2] : name;
        var words = new StringBuilder();
        foreach (var c in name)
        {
            _ = c == '_' ? words.Append(' ') : char.IsAsciiLetterUpper(c) ? words.Append(' ').Append(char.ToLower(c, CultureInfo.InvariantCulture)) : words.Append(c);
        }

        return words.ToString();
    }

    private static Dictionary<string, JsonNode?> Flatten(JsonObject record, IReadOnlyCollection<string> fields)
    {
        var flat = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            if (field != Ext)
            {
                flat[field] = record[field];
                continue;
            }

            foreach (var (key, value) in record[Ext] as JsonObject ?? [])
            {
                flat[ExtPrefix + key] = value;
            }
        }

        return flat;
    }

    private static JsonNode? Read(JsonObject record, string path) =>
        path.StartsWith(ExtPrefix, StringComparison.Ordinal) ? (record[Ext] as JsonObject)?[path[ExtPrefix.Length..]] : record[path];

    private static void Write(JsonObject patch, string path, JsonNode? value)
    {
        if (!path.StartsWith(ExtPrefix, StringComparison.Ordinal))
        {
            patch[path] = value?.DeepClone();
            return;
        }

        if (patch[Ext] is not JsonObject ext)
        {
            patch[Ext] = ext = [];
        }

        ext[path[ExtPrefix.Length..]] = value?.DeepClone();
    }

    /// <summary>By what they'd be stored as: a value just set and the same one read back can be different kinds of node.</summary>
    private static bool Same(JsonNode? a, JsonNode? b) =>
        a is null || b is null ? a is null && b is null : JsonElement.DeepEquals(JsonSerializer.SerializeToElement(a), JsonSerializer.SerializeToElement(b));
}
