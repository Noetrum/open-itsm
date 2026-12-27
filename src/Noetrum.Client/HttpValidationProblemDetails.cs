namespace Noetrum.Client.Models;

/// <summary>Thrown when the server refuses the values sent; <see cref="FieldErrors"/> says which and why.</summary>
public partial class HttpValidationProblemDetails
{
    /// <summary>What's wrong with each field, by its path in the request, such as <c>tasks[0].title</c>.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> FieldErrors => FieldErrorReader.Read(Errors?.AdditionalData);
}
