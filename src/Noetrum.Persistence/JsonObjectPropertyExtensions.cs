using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Noetrum.Persistence;

public static class JsonObjectPropertyExtensions
{
    internal static readonly ValueConverter<JsonObject, string> Converter = new(
        value => value.ToJsonString(null),
        json => (JsonObject)JsonNode.Parse(json, null, default)!);

    // Structural comparison so in-place edits to the object are detected as changes.
    private static readonly ValueComparer<JsonObject> Comparer = new(
        (a, b) => JsonNode.DeepEquals(a, b),
        value => value.ToJsonString(null).GetHashCode(StringComparison.Ordinal),
        value => (JsonObject)value.DeepClone());

    private static readonly ValueConverter<JsonNode, string> NodeConverter = new(
        value => value.ToJsonString(null),
        json => JsonNode.Parse(json, null, default)!);

    private static readonly ValueComparer<JsonNode> NodeComparer = new(
        (a, b) => JsonNode.DeepEquals(a, b),
        value => value.ToJsonString(null).GetHashCode(StringComparison.Ordinal),
        value => value.DeepClone());

    /// <summary>Stores any JSON value (object, array or literal) in a <c>jsonb</c> column with structural change tracking.</summary>
    public static PropertyBuilder<JsonNode> HasJsonbConversion(this PropertyBuilder<JsonNode> property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return property.HasConversion(NodeConverter, NodeComparer).HasColumnType("jsonb");
    }

    /// <summary>Stores a <see cref="JsonObject"/> in a <c>jsonb</c> column with structural change tracking.</summary>
    public static PropertyBuilder<JsonObject> HasJsonbConversion(this PropertyBuilder<JsonObject> property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return property.HasConversion(Converter, Comparer).HasColumnType("jsonb");
    }

    /// <summary>The same conversion, for a property whose provider can't store a <see cref="JsonObject"/> itself.</summary>
    internal static void Convert(IMutableProperty property)
    {
        property.SetValueConverter(Converter);
        property.SetValueComparer(Comparer);
    }
}
