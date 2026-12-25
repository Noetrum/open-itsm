using System.Reflection;

namespace Noetrum.Host.Tests;

/// <summary>Modules talk through public contracts and events in shared libraries, never by referencing each other.</summary>
public sealed class ModuleBoundaryTests
{
    private const string ModulePrefix = "Noetrum.Modules.";

    public static TheoryData<string> Modules => [.. LoadModules().Select(a => a.GetName().Name!)];

    [Fact]
    public void Host_composes_the_expected_modules()
    {
        Assert.Equal(
            ["Noetrum.Modules.Access", "Noetrum.Modules.Audit", "Noetrum.Modules.Metadata"],
            LoadModules().Select(a => a.GetName().Name!).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_does_not_reference_another_module(string module)
    {
        var assembly = Assembly.Load(module);

        var offending = assembly.GetReferencedAssemblies()
            .Select(r => r.Name!)
            .Where(name => name.StartsWith(ModulePrefix, StringComparison.Ordinal) && name != module)
            .ToList();

        Assert.True(offending.Count == 0, $"{module} references {string.Join(", ", offending)}");
    }

    private static IEnumerable<Assembly> LoadModules() =>
        typeof(NoetrumHostExtensions).Assembly.GetReferencedAssemblies()
            .Where(r => r.Name!.StartsWith(ModulePrefix, StringComparison.Ordinal))
            .Select(Assembly.Load);
}
