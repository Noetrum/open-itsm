using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Noetrum.Expressions;

/// <summary>Resolves JSON Logic <c>var</c> paths such as <c>"ext.severity"</c> or <c>"items.0.name"</c>.</summary>
public static class DataPath
{
    /// <summary>Returns the node at <paramref name="path"/>, or <c>null</c> if any segment is missing. The result is not cloned.</summary>
    public static JsonNode? Resolve(JsonNode? data, JsonNode? path)
    {
        var text = JsonSemantics.KindOf(path) switch
        {
            JsonValueKind.Null => string.Empty,
            JsonValueKind.Number => JsonSemantics.FormatNumber(JsonSemantics.ToNumber(path)),
            _ => JsonSemantics.ToText(path),
        };

        return Resolve(data, text);
    }

    public static JsonNode? Resolve(JsonNode? data, string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return data;
        }

        var current = data;
        foreach (var segment in path.Split('.'))
        {
            current = current switch
            {
                JsonObject obj => obj.TryGetPropertyValue(segment, out var child) ? child : null,
                JsonArray arr when int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                    && index < arr.Count => arr[index],
                _ => null,
            };

            if (current is null)
            {
                return null;
            }
        }

        return current;
    }
}
