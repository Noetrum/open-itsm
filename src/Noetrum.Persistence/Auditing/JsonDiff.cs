using System.Text.Json.Nodes;

namespace Noetrum.Persistence.Auditing;

/// <summary>Key-level differences between two JSON values. Objects are compared recursively; arrays and scalars as a whole.</summary>
public static class JsonDiff
{
    public static IReadOnlyList<AuditChange> Diff(string path, JsonNode? before, JsonNode? after)
    {
        ArgumentNullException.ThrowIfNull(path);
        var changes = new List<AuditChange>();
        Walk(path, before, after, changes);
        return changes;
    }

    private static void Walk(string path, JsonNode? before, JsonNode? after, List<AuditChange> changes)
    {
        // A missing side next to an object (create/delete, or a key added/removed) expands to key paths.
        if (before is null && after is JsonObject)
        {
            before = new JsonObject();
        }
        else if (after is null && before is JsonObject)
        {
            after = new JsonObject();
        }

        if (before is JsonObject oldObject && after is JsonObject newObject)
        {
            var keys = oldObject.Select(p => p.Key)
                .Union(newObject.Select(p => p.Key), StringComparer.Ordinal)
                .Order(StringComparer.Ordinal);

            foreach (var key in keys)
            {
                oldObject.TryGetPropertyValue(key, out var oldValue);
                newObject.TryGetPropertyValue(key, out var newValue);
                Walk($"{path}.{key}", oldValue, newValue, changes);
            }

            return;
        }

        if (!JsonNode.DeepEquals(before, after))
        {
            changes.Add(new AuditChange(path, before?.DeepClone(), after?.DeepClone()));
        }
    }
}
