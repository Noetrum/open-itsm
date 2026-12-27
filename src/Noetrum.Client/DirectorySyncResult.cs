namespace Noetrum.Client.Models;

/// <summary>What became of one person in a directory sync; <see cref="FieldErrors"/> says why it failed.</summary>
public partial class DirectorySyncResult
{
    /// <summary>What's wrong with each field of the entry. An empty name stands for the entry as a whole.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> FieldErrors => FieldErrorReader.Read(Errors?.AdditionalData);
}
