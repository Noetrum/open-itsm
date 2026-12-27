using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Kiota.Abstractions.Serialization;

namespace Noetrum.Client.Models;

/// <summary>
/// Free-form JSON: extension fields, catalog answers, conditions and merge patches (where null clears a field).
/// <code>
/// var patch = new JsonObject { ["status"] = "in_progress", ["assigneeId"] = null };
/// </code>
/// </summary>
/// <remarks>
/// Replaces the class Kiota would generate, which reads text that looks like a date as a time in the local time zone.
/// Here values stay as they are.
/// </remarks>
public sealed class JsonObject : IParsable
{
    /// <summary>An empty object.</summary>
    public JsonObject()
        : this([])
    {
    }

    /// <summary>Wraps <paramref name="values"/>.</summary>
    public JsonObject(System.Text.Json.Nodes.JsonObject values)
    {
        ArgumentNullException.ThrowIfNull(values);
        Values = values;
    }

    /// <summary>The content, to read or change.</summary>
    public System.Text.Json.Nodes.JsonObject Values { get; }

    /// <summary>A value by name; null when it's absent or null.</summary>
    public JsonNode? this[string name]
    {
        get => Values[name];
        set => Values[name] = value;
    }

    /// <summary>Used when reading responses.</summary>
    public static JsonObject CreateFromDiscriminatorValue(IParseNode parseNode)
    {
        ArgumentNullException.ThrowIfNull(parseNode);
        return new JsonObject(ToNode(parseNode.GetObjectValue(UntypedNode.CreateFromDiscriminatorValue)) as System.Text.Json.Nodes.JsonObject ?? []);
    }

    /// <inheritdoc />
    public IDictionary<string, Action<IParseNode>> GetFieldDeserializers() => new Dictionary<string, Action<IParseNode>>();

    /// <inheritdoc />
    public void Serialize(ISerializationWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        foreach (var (name, value) in Values)
        {
            writer.WriteObjectValue(name, FromNode(value));
        }
    }

    /// <summary>Converts a value of any kind, such as a catalog answer, to System.Text.Json.</summary>
    public static JsonNode? ToNode(UntypedNode? value) => value switch
    {
        null or UntypedNull => null,
        UntypedObject o => new System.Text.Json.Nodes.JsonObject(o.GetValue().Select(p => KeyValuePair.Create(p.Key, ToNode(p.Value)))),
        UntypedArray a => new JsonArray([.. a.GetValue().Select(ToNode)]),
        UntypedString s => JsonValue.Create(s.GetValue()),
        UntypedBoolean b => JsonValue.Create(b.GetValue()),
        UntypedInteger i => JsonValue.Create(i.GetValue()),
        UntypedLong l => JsonValue.Create(l.GetValue()),
        UntypedDecimal d => JsonValue.Create(d.GetValue()),
        UntypedFloat f => JsonValue.Create(f.GetValue()),
        UntypedDouble d => JsonValue.Create(d.GetValue()),
        _ => throw new NotSupportedException($"Unexpected JSON value {value.GetType().Name}."),
    };

    /// <summary>Converts System.Text.Json to a value of any kind.</summary>
    public static UntypedNode FromNode(JsonNode? value) => value switch
    {
        null => new UntypedNull(),
        System.Text.Json.Nodes.JsonObject o => new UntypedObject(o.ToDictionary(p => p.Key, p => FromNode(p.Value))),
        JsonArray a => new UntypedArray([.. a.Select(FromNode)]),
        _ => FromScalar(value),
    };

    private static UntypedNode FromScalar(JsonNode value)
    {
        // Through JSON text, so dates, ids and enums given as .NET values are written as the server expects.
        using var document = JsonDocument.Parse(value.ToJsonString());
        var element = document.RootElement;
        return element.ValueKind switch
        {
            JsonValueKind.String => new UntypedString(element.GetString()),
            JsonValueKind.True or JsonValueKind.False => new UntypedBoolean(element.GetBoolean()),
            JsonValueKind.Number when element.TryGetInt64(out var whole) => new UntypedLong(whole),
            JsonValueKind.Number when element.TryGetDecimal(out var number) => new UntypedDecimal(number),
            JsonValueKind.Number => new UntypedDouble(element.GetDouble()),
            _ => new UntypedNull(),
        };
    }
}
