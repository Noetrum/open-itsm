using System.Reflection;

namespace Noetrum.Host.Tests;

/// <summary>
/// Modules talk through public contracts and events, never by referencing each other. A module may
/// reference another module's <c>.Contracts</c> assembly; contracts assemblies reference no module.
/// </summary>
public sealed class ModuleBoundaryTests
{
    private const string ModulePrefix = "Noetrum.Modules.";
    private const string ContractsSuffix = ".Contracts";

    public static TheoryData<string> Modules => [.. LoadModules().Select(a => a.GetName().Name!)];

    [Fact]
    public void Host_composes_the_expected_modules()
    {
        Assert.Equal(
            ["Noetrum.Modules.Access", "Noetrum.Modules.Audit", "Noetrum.Modules.Automation", "Noetrum.Modules.Cmdb", "Noetrum.Modules.EmailIntake", "Noetrum.Modules.Integrations", "Noetrum.Modules.Knowledge", "Noetrum.Modules.Metadata", "Noetrum.Modules.Notifications", "Noetrum.Modules.People", "Noetrum.Modules.ServiceDesk", "Noetrum.Modules.Settings", "Noetrum.Modules.Sla"],
            LoadModules().Select(a => a.GetName().Name!).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_does_not_reference_another_module(string module)
    {
        var assembly = Assembly.Load(module);

        var offending = assembly.GetReferencedAssemblies()
            .Select(r => r.Name!)
            .Where(name => name.StartsWith(ModulePrefix, StringComparison.Ordinal) && name != module && !IsContracts(name))
            .ToList();

        Assert.True(offending.Count == 0, $"{module} references {string.Join(", ", offending)}");
    }

    [Theory]
    [InlineData("Noetrum.Modules.Metadata")]
    [InlineData("Noetrum.Modules.People")]
    public void ServiceDesk_uses_other_modules_only_through_their_contracts(string module)
    {
        var references = Assembly.Load("Noetrum.Modules.ServiceDesk").GetReferencedAssemblies().Select(r => r.Name).ToList();

        Assert.Contains($"{module}.Contracts", references);
        Assert.DoesNotContain(module, references);
    }

    [Fact]
    public void Contracts_assemblies_reference_no_module()
    {
        var contracts = LoadModules()
            .SelectMany(m => m.GetReferencedAssemblies())
            .Where(r => IsContracts(r.Name!))
            .DistinctBy(r => r.Name)
            .Select(Assembly.Load)
            .ToList();

        Assert.NotEmpty(contracts);
        foreach (var assembly in contracts)
        {
            var offending = assembly.GetReferencedAssemblies()
                .Select(r => r.Name!)
                .Where(name => name.StartsWith(ModulePrefix, StringComparison.Ordinal))
                .ToList();

            Assert.True(offending.Count == 0, $"{assembly.GetName().Name} references {string.Join(", ", offending)}");
        }
    }

    private static bool IsContracts(string name) => name.EndsWith(ContractsSuffix, StringComparison.Ordinal);

    private static IEnumerable<Assembly> LoadModules() =>
        typeof(NoetrumHostExtensions).Assembly.GetReferencedAssemblies()
            .Where(r => r.Name!.StartsWith(ModulePrefix, StringComparison.Ordinal) && !IsContracts(r.Name))
            .Select(Assembly.Load);
}
