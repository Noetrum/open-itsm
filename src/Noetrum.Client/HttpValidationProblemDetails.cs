using Microsoft.Kiota.Abstractions.Serialization;

namespace Noetrum.Client.Models;

/// <summary>Thrown when the server refuses the values sent; <see cref="FieldErrors"/> says which and why.</summary>
public partial class HttpValidationProblemDetails
{
    /// <summary>What's wrong with each field, by its path in the request, such as <c>tasks[0].title</c>.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> FieldErrors =>
        (Errors?.AdditionalData ?? new Dictionary<string, object>()).ToDictionary(e => e.Key, e => Messages(e.Value), StringComparer.Ordinal);

    private static IReadOnlyList<string> Messages(object value) =>
        value is UntypedArray list ? [.. list.GetValue().OfType<UntypedString>().Select(m => m.GetValue()).OfType<string>()] : [];
}
