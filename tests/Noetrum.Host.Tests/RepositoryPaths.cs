namespace Noetrum.Host.Tests;

internal static class RepositoryPaths
{
    /// <summary>The directory holding <c>Noetrum.slnx</c>, found by walking up from the test binaries.</summary>
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Noetrum.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root (Noetrum.slnx) above " + AppContext.BaseDirectory);
    }
}
