using System.Text.Json.Nodes;

namespace Noetrum.Expressions;

/// <summary>
/// The data an expression is evaluated against.
/// </summary>
/// <param name="Data">The current record (or the current item inside <c>map</c>/<c>filter</c>/etc.).</param>
/// <param name="Previous">
/// The record as it was before the pending change, used by <c>changed</c> and <c>previous</c>.
/// <c>null</c> when the record is being created or when no prior state applies.
/// </param>
public sealed record EvaluationContext(JsonNode? Data, JsonNode? Previous = null)
{
    /// <summary>Creates a scope for an array iteration; the item has no prior state.</summary>
    public EvaluationContext ForItem(JsonNode? item) => this with { Data = item, Previous = null };
}
