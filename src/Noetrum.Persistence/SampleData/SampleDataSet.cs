namespace Noetrum.Persistence.SampleData;

/// <summary>Ids of what earlier loaders created, by a readable key (person <c>agent</c>, group <c>network</c>, ...).</summary>
public sealed class SampleDataSet(string issuer, DateTimeOffset now)
{
    /// <summary>Who the audit trail names for sample data.</summary>
    public const string ActorName = "sample-data";

    private readonly Dictionary<(string Kind, string Key), Guid> _ids = [];

    /// <summary>The token issuer sample people belong to.</summary>
    public string Issuer { get; } = issuer;

    /// <summary>When loading started; sample dates are relative to it.</summary>
    public DateTimeOffset Now { get; } = now;

    public void Add(string kind, string key, Guid id) => _ids[(kind, key)] = id;

    public Guid Get(string kind, string key) =>
        _ids.TryGetValue((kind, key), out var id) ? id : throw new KeyNotFoundException($"Sample {kind} '{key}' wasn't loaded.");

    public bool TryGet(string kind, string key, out Guid id) => _ids.TryGetValue((kind, key), out id);

    /// <summary>Stops loading when something was refused: sample data is fixed, so it fell out of step with the code. The tests catch that.</summary>
    public static void Check(string what, IReadOnlyDictionary<string, string[]>? errors)
    {
        if (errors is not null)
        {
            throw new InvalidOperationException($"Sample data '{what}' was refused: {string.Join(" ", errors.Select(e => $"{e.Key}: {string.Join(" ", e.Value)}"))}");
        }
    }

    public static class Kinds
    {
        public const string Person = "person";
        public const string Group = "group";
        public const string ConfigurationItem = "ci";
        public const string WorkItem = "workitem";
    }
}
