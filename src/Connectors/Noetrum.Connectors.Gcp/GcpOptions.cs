using System.Text.RegularExpressions;

namespace Noetrum.Connectors.Gcp;

/// <summary>The form of the DNS names Google gives instances inside a network.</summary>
internal enum InternalDns
{
    /// <summary>Not known, so instances without a host name of their own are reported without one.</summary>
    Unknown,

    /// <summary><c>name.zone.c.project.internal</c></summary>
    Zonal,

    /// <summary><c>name.c.project.internal</c></summary>
    Global,
}

/// <summary>Which projects to read. The credentials aren't here: Google's library finds them where it always does.</summary>
internal sealed partial class GcpOptions
{
    public const string SectionName = "Gcp";

    /// <summary>Ids of the projects to read.</summary>
    public IList<string> Projects { get; } = [];

    /// <summary>How to work out the host name of instances that don't have one of their own.</summary>
    public InternalDns InternalDns { get; set; }

    /// <summary>The configuration item type for instances: <c>server</c> or another type derived from hardware.</summary>
    public string ServerType { get; set; } = "server";

    internal bool IsValid() =>
        Projects.Count > 0 && Projects.All(p => ProjectId().IsMatch(p)) && Enum.IsDefined(InternalDns) && !string.IsNullOrWhiteSpace(ServerType);

    /// <summary>It becomes part of the address that's called. Old projects can have a domain in front, as in <c>example.com:project</c>.</summary>
    [GeneratedRegex(@"^([a-z0-9][a-z0-9.-]*:)?[a-z][a-z0-9-]{4,28}[a-z0-9]\z", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectId();
}
