using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Noetrum.Authorization.Tests;

/// <summary>
/// Any change to what a built-in role grants must be deliberate and reviewed. If this test fails
/// after an intentional change, rerun with <c>UPDATE_SNAPSHOTS=1</c> and commit the updated snapshot.
/// </summary>
public sealed class BuiltInRoleSnapshotTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    [Fact]
    public void Built_in_role_grants_match_reviewed_snapshot()
    {
        var actual = JsonSerializer.Serialize(
            BuiltInRoles.All.Select(r => new
            {
                r.Key,
                r.IsPrivileged,
                Grants = r.Grants
                    .Select(g => $"{g.Permission}:{g.Scope}")
                    .Order(StringComparer.Ordinal)
                    .ToArray(),
            }),
            JsonOptions) + "\n";

        var path = SnapshotPath();
        if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1")
        {
            File.WriteAllText(path, actual);
        }

        Assert.True(File.Exists(path), $"Snapshot missing: {path}. Run with UPDATE_SNAPSHOTS=1 to create it.");
        Assert.Equal(File.ReadAllText(path).ReplaceLineEndings("\n"), actual);
    }

    private static string SnapshotPath([CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "Snapshots", "built-in-roles.json");
}
