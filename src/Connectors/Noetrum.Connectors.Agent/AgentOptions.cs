using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Agent;

/// <summary>The Noetrum server the agent reports to.</summary>
internal sealed class ServerOptions
{
    public const string SectionName = "Noetrum";

    public Uri? Url { get; set; }

    /// <summary>Allows an http address, which sends the device's key unencrypted. Only for trying things out.</summary>
    public bool AllowInsecureHttp { get; set; }

    internal bool IsValid() => NoetrumOptions.IsUsable(Url, AllowInsecureHttp);
}

internal sealed class AgentOptions
{
    public const string SectionName = "Agent";

    /// <summary>Holds the settings, the enrolment key and the device's own key. Only administrators may read it.</summary>
    public string StatePath { get; set; } = DefaultStatePath();

    /// <summary>Waits up to this long before starting, so that devices switched on together don't all call at once.</summary>
    public TimeSpan RandomDelay { get; set; }

    /// <summary>Also reports the programs installed for everyone who uses the device.</summary>
    public bool ReportSoftware { get; set; } = true;

    /// <summary>Shows what would be reported, and sends and changes nothing.</summary>
    public bool DryRun { get; set; }

    internal bool IsValid() => !string.IsNullOrWhiteSpace(StatePath) && RandomDelay >= TimeSpan.Zero && RandomDelay <= TimeSpan.FromHours(4);

    private static string DefaultStatePath() =>
        OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Noetrum Agent")
        : OperatingSystem.IsMacOS() ? "/Library/Application Support/Noetrum Agent"
        : "/var/lib/noetrum-agent";
}
