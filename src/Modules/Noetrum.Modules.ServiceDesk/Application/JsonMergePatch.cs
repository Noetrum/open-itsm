using System.Text.Json.Nodes;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>RFC 7396 JSON Merge Patch for JSON objects.</summary>
public static class JsonMergePatch
{
    /// <summary>Returns a new object: <paramref name="target"/> with <paramref name="patch"/> applied. Neither input is modified.</summary>
    public static JsonObject Apply(JsonObject target, JsonObject patch)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(patch);

        var result = (JsonObject)target.DeepClone();
        foreach (var (key, value) in patch)
        {
            if (value is null)
            {
                result.Remove(key);
            }
            else if (value is JsonObject patchObject)
            {
                var existing = result[key] as JsonObject ?? [];
                result[key] = Apply(existing, patchObject);
            }
            else
            {
                result[key] = value.DeepClone();
            }
        }

        return result;
    }
}
