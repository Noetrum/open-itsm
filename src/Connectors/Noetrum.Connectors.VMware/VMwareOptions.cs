namespace Noetrum.Connectors.VMware;

/// <summary>Which vCenter to read, and the account to read it with.</summary>
internal sealed class VMwareOptions
{
    public const string SectionName = "VMware";

    /// <summary>The vCenter server, such as <c>https://vcenter.example.com</c>.</summary>
    public Uri? Url { get; set; }

    /// <summary>With its domain, such as <c>noetrum@vsphere.local</c>.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Keep this in a secret store or environment variable.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Also report the hosts the machines run on.</summary>
    public bool IncludeHosts { get; set; } = true;

    /// <summary>The configuration item type for virtual machines: <c>server</c> or another type derived from hardware.</summary>
    public string ServerType { get; set; } = "server";

    /// <summary>The type for hosts.</summary>
    public string HostType { get; set; } = "hypervisor_host";

    internal bool IsValid() =>
        Url is { IsAbsoluteUri: true, Scheme: "https", AbsolutePath: "/", Query: "", UserInfo: "" }
        && !string.IsNullOrWhiteSpace(UserName) && !UserName.Contains(':', StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(Password)
        && !string.IsNullOrWhiteSpace(ServerType) && !string.IsNullOrWhiteSpace(HostType);
}
