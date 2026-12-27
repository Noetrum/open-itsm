using Microsoft.Kiota.Abstractions.Serialization;

namespace Noetrum.Client;

/// <summary>Reads the API's field errors, which Kiota leaves untyped because the field names aren't known in advance.</summary>
internal static class FieldErrorReader
{
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Read(IDictionary<string, object>? errors) =>
        (errors ?? new Dictionary<string, object>()).ToDictionary(e => e.Key, e => Messages(e.Value), StringComparer.Ordinal);

    private static IReadOnlyList<string> Messages(object value) =>
        value is UntypedArray list ? [.. list.GetValue().OfType<UntypedString>().Select(m => m.GetValue()).OfType<string>()] : [];
}
