using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Agent;

internal interface ILocalDevice
{
    /// <summary>What this computer is, and its address on the network.</summary>
    /// <param name="macBefore">The network adapter reported last.</param>
    Task<(Finding Finding, string? Address)> ReadAsync(string? macBefore, CancellationToken cancellationToken);
}

internal sealed class LocalDevice(IOptions<ServerOptions> server) : ILocalDevice
{
    public async Task<(Finding Finding, string? Address)> ReadAsync(string? macBefore, CancellationToken cancellationToken)
    {
        var network = await LocalNetwork.ReadAsync(server.Value.Url!, cancellationToken);
        var address = network.Address ?? IPAddress.None;
        var finding = OperatingSystem.IsWindows() ? await ReadWindowsAsync(address, cancellationToken)
            : OperatingSystem.IsMacOS() ? MacFacts.Read(await ShellAsync(MacFacts.Script, cancellationToken))
            : LinuxFacts.Read(await ShellAsync(LinuxFacts.Script, cancellationToken), address);
        return finding is null
            ? throw new PlatformNotSupportedException("The agent runs on Windows, macOS and Linux.")
            : (finding with { MacAddress = network.MacAddress(macBefore) }, network.Address?.ToString());
    }

    private static Task<string> ShellAsync(string script, CancellationToken cancellationToken) =>
        SystemCommands.ReadAsync("/bin/sh", ["-c", script.ReplaceLineEndings("\n")], cancellationToken);

    private static async Task<Finding> ReadWindowsAsync(IPAddress address, CancellationToken cancellationToken)
    {
        var powerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var output = await SystemCommands.ReadAsync(powerShell, ["-NoProfile", "-NonInteractive", "-Command", WindowsQuery.Script.ReplaceLineEndings(" ")], cancellationToken);
        var classes = WindowsQuery.Read(output);
        return await WindowsFacts.ReadAsync(name => Task.FromResult(classes.GetValueOrDefault(name) ?? []), address);
    }
}

/// <summary>Reads WMI through PowerShell, which every Windows has.</summary>
internal static class WindowsQuery
{
    /// <summary>Only reads. On one line and without double quotes, so it survives being passed as an argument. A class that can't be read is left out.</summary>
    public const string Script = """
        $ErrorActionPreference = 'Stop';
        [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false;
        $wanted = @{
        Win32_OperatingSystem = 'Caption', 'Version', 'ProductType';
        Win32_ComputerSystem = 'Manufacturer', 'Model', 'DNSHostName', 'Name', 'Domain', 'PartOfDomain', 'TotalPhysicalMemory';
        Win32_BIOS = @('SerialNumber');
        Win32_ComputerSystemProduct = @('UUID');
        Win32_Processor = @('NumberOfCores');
        Win32_DiskDrive = 'InterfaceType', 'Size'
        };
        $found = @{};
        foreach ($class in $wanted.Keys) {
        try { $found[$class] = @(Get-CimInstance -ClassName $class -Property $wanted[$class] | Select-Object -Property $wanted[$class]) } catch { }
        };
        ConvertTo-Json -InputObject $found -Depth 4 -Compress
        """;

    public static Dictionary<string, IReadOnlyList<WmiObject>> Read(string json)
    {
        using var document = JsonDocument.Parse(json.TrimStart('\uFEFF'));
        return document.RootElement.EnumerateObject().ToDictionary(c => c.Name, c => Items(c.Value), StringComparer.Ordinal);
    }

    /// <summary>Windows PowerShell can write an array as <c>{"value":[...],"Count":n}</c>.</summary>
    private static IReadOnlyList<WmiObject> Items(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Array => [.. value.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).Select(Item)],
        JsonValueKind.Object when value.TryGetProperty("value", out var items) => Items(items),
        JsonValueKind.Object => [Item(value)],
        _ => [],
    };

    private static WmiObject Item(JsonElement item) => new(item.EnumerateObject().Where(p => p.Value.ValueKind != JsonValueKind.Null)
        .ToLookup(
            p => p.Name,
            p => p.Value.ValueKind switch
            {
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => p.Value.ToString().Trim(),
            },
            StringComparer.Ordinal));
}
