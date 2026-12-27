namespace Noetrum.Persistence.SampleData;

/// <summary>
/// One module's part of the sample organisation. Loaders run in <see cref="Order"/>, sharing what earlier ones
/// created through <see cref="SampleDataSet"/>; they only run when no loader reports existing data.
/// </summary>
public interface ISampleDataLoader
{
    /// <summary>People first (10), then configuration items (20), service levels (25), automation (26), the catalog (28), work items (30), links (40) and knowledge (50).</summary>
    int Order { get; }

    /// <summary>Whether the module already holds data people entered, in which case nothing is loaded anywhere.</summary>
    Task<bool> HasDataAsync(CancellationToken cancellationToken);

    Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken);
}
