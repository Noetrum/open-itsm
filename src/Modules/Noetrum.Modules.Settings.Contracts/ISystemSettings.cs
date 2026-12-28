namespace Noetrum.Modules.Settings.Contracts;

/// <summary>Reads settings administrators can change while the app runs.</summary>
public interface ISystemSettings
{
    /// <summary>
    /// The saved value, or the definition's default while none is saved. Read from the database on every call, so a
    /// change applies at once on every instance.
    /// </summary>
    /// <exception cref="ArgumentException">No module registered a setting with this key.</exception>
    Task<int> GetAsync(string key, CancellationToken cancellationToken);
}
