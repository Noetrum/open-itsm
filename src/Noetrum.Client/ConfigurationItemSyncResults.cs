namespace Noetrum.Client.Models;

/// <summary>What became of one configuration item in a batch; <see cref="FieldErrors"/> says why it failed.</summary>
public partial class CiBatchUpsertResult
{
    /// <summary>What's wrong with each field of the item. An empty name stands for the item as a whole.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> FieldErrors => FieldErrorReader.Read(Errors?.AdditionalData);
}

/// <summary>An item that couldn't be recorded as missing; <see cref="FieldErrors"/> says why.</summary>
public partial class MissingItemFailure
{
    /// <summary>What's wrong with each field of the item. An empty name stands for the item as a whole.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> FieldErrors => FieldErrorReader.Read(Errors?.AdditionalData);
}
