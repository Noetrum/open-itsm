namespace Noetrum.Persistence;

/// <summary>
/// Data a module adds after migrations, for built-in rows that migrations can't safely seed (for example a new value
/// in a list an earlier release created, whose key an administrator may already use). Runs on every start in its
/// own scope, so it must add only what's missing and adopt rows that already exist.
/// </summary>
public interface IStartupSeed
{
    Task SeedAsync(CancellationToken cancellationToken);
}
