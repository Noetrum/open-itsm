using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Collector;

/// <summary>What to scan, when and how.</summary>
internal sealed class ScanOptions : ScheduleOptions
{
    public new const string SectionName = "Scan";

    /// <summary>More than this is more likely a typing error than a network someone wants scanned.</summary>
    public const int MaxAddresses = 65_536;

    public ScanOptions() => Interval = TimeSpan.FromHours(6);

    /// <summary>Networks, ranges and addresses. Nothing else is ever contacted, whatever a device says about its neighbours.</summary>
    public IList<string> Targets { get; } = [];

    /// <summary>Addresses in <see cref="Targets"/> to leave alone.</summary>
    public IList<string> Exclude { get; } = [];

    /// <summary>Addresses scanned at the same time.</summary>
    public int Concurrency { get; set; } = 64;

    /// <summary>How long to wait for a device to answer at all.</summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>How long signing in and reading one device may take per protocol.</summary>
    public TimeSpan DeviceTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>How long a device must be unseen before it's reported missing: laptops leave and servers are down for maintenance.</summary>
    public TimeSpan MissingAfter { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Whether items of missing devices become Inactive, or are only marked.</summary>
    public bool MakeMissingInactive { get; set; } = true;

    /// <summary>The share of known devices one run may report missing (or five, if that's more), in case the scan went wrong.</summary>
    public int MaxMissingPercent { get; set; } = 10;

    /// <summary>Log what would be reported, and send nothing.</summary>
    public bool DryRun { get; set; }

    /// <summary>Directory for the ids of known devices and for SSH host keys.</summary>
    public string StatePath { get; set; } = "state";

    internal override bool IsValid() =>
        base.IsValid()
        && Targets.Count > 0
        && Targets.Concat(Exclude).All(t => AddressRange.Parse(t) is not null)
        && Targets.All(t => AddressRange.Parse(t)!.Count <= MaxAddresses)
        && Targets.Sum(t => (long)AddressRange.Parse(t)!.Count) <= MaxAddresses
        && Concurrency is >= 1 and <= 512
        && ConnectTimeout >= TimeSpan.FromMilliseconds(100) && ConnectTimeout <= TimeSpan.FromSeconds(30)
        && DeviceTimeout >= TimeSpan.FromSeconds(5) && DeviceTimeout <= TimeSpan.FromMinutes(10)
        && MissingAfter >= TimeSpan.FromDays(1) && MissingAfter <= TimeSpan.FromDays(3650)
        && MaxMissingPercent is >= 0 and <= 100
        && !string.IsNullOrWhiteSpace(StatePath);
}

/// <summary>The configuration item type for each kind of device: <c>hardware</c>'s derived types. Kinds without one are skipped.</summary>
internal sealed class TypeOptions
{
    public const string SectionName = "Types";

    public string Computer { get; set; } = "computer";

    public string Server { get; set; } = "server";

    public string NetworkDevice { get; set; } = "network_device";

    /// <summary>Noetrum has no built-in type for printers.</summary>
    public string Printer { get; set; } = string.Empty;

    /// <summary>Devices that answer to SNMP but are none of the above, such as power supplies and cameras.</summary>
    public string Other { get; set; } = string.Empty;

    public string? For(DeviceKind kind)
    {
        var type = kind switch
        {
            DeviceKind.Computer => Computer,
            DeviceKind.Server => Server,
            DeviceKind.NetworkDevice => NetworkDevice,
            DeviceKind.Printer => Printer,
            _ => Other,
        };
        return string.IsNullOrWhiteSpace(type) ? null : type.Trim();
    }
}

/// <summary>A way to sign in to devices. It never leaves the collector, except to the devices it's for.</summary>
internal abstract class ScanCredential
{
    /// <summary>What the log calls it.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The addresses it's tried on, in the notation of <see cref="ScanOptions.Targets"/>. Empty for all that are scanned.</summary>
    public IList<string> Targets { get; } = [];

    internal virtual bool IsValid() => !string.IsNullOrWhiteSpace(Name) && Targets.All(t => AddressRange.Parse(t) is not null);

    internal bool AppliesTo(System.Net.IPAddress address) => Targets.Count == 0 || Targets.Any(t => AddressRange.Parse(t)!.Contains(address));

    internal static bool AreValid(IEnumerable<ScanCredential> credentials)
    {
        var all = credentials.ToList();
        return all.All(c => c.IsValid()) && all.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == all.Count;
    }
}

internal enum SnmpVersion
{
    /// <summary>Signed and encrypted.</summary>
    V3,

    /// <summary>Sends the community, which works as a password, unencrypted to every address it's tried on.</summary>
    V2c,
}

internal enum SnmpAuthentication
{
    Sha256,
    Sha384,
    Sha512,

    /// <summary>For older devices that have nothing better.</summary>
    Sha1,
}

internal enum SnmpEncryption
{
    Aes128,
    Aes192,
    Aes256,
}

internal sealed class SnmpCredential : ScanCredential
{
    public SnmpVersion Version { get; set; }

    /// <summary>For v2c only.</summary>
    public string Community { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    public SnmpAuthentication Authentication { get; set; }

    public string AuthenticationPassword { get; set; } = string.Empty;

    public SnmpEncryption Encryption { get; set; }

    public string EncryptionPassword { get; set; } = string.Empty;

    // Eight characters is SNMPv3's own minimum. Without signing and encryption v3 is no better than v2c, so there's no setting for that.
    internal override bool IsValid() => base.IsValid() && Enum.IsDefined(Version) && Enum.IsDefined(Authentication) && Enum.IsDefined(Encryption)
        && (Version == SnmpVersion.V2c
            ? Community.Length > 0
            : UserName.Length > 0 && Community.Length == 0 && AuthenticationPassword.Length >= 8 && EncryptionPassword.Length >= 8);
}

internal sealed class SnmpOptions
{
    public const string SectionName = "Snmp";

    public int Port { get; set; } = 161;

    public IList<SnmpCredential> Credentials { get; } = [];

    internal bool IsValid() => Port is > 0 and <= 65535 && ScanCredential.AreValid(Credentials);
}

internal sealed class SshCredential : ScanCredential
{
    public string UserName { get; set; } = string.Empty;

    /// <summary>A private key, which unlike a password can't be stolen by the device it's tried on.</summary>
    public string PrivateKeyFile { get; set; } = string.Empty;

    public string PrivateKeyPassphrase { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    internal override bool IsValid() => base.IsValid() && UserName.Length > 0 && (PrivateKeyFile.Length > 0 != Password.Length > 0);
}

internal sealed class SshOptions
{
    public const string SectionName = "Ssh";

    public int Port { get; set; } = 22;

    /// <summary>Keys of the hosts that may be signed in to, in OpenSSH's format. By default <c>known_hosts</c> in the state directory.</summary>
    public string KnownHostsFile { get; set; } = string.Empty;

    /// <summary>
    /// Trust a host's key the first time it's seen, and remember it. Whatever answers on a scanned address is then signed in to.
    /// A key that changed is refused either way.
    /// </summary>
    public bool TrustNewHosts { get; set; }

    /// <summary>Read the serial number with <c>sudo -n</c>, since only root may.</summary>
    public bool UseSudo { get; set; }

    public IList<SshCredential> Credentials { get; } = [];

    internal bool IsValid() => Port is > 0 and <= 65535 && ScanCredential.AreValid(Credentials);
}

internal sealed class WinRmCredential : ScanCredential
{
    /// <summary><c>user@EXAMPLE.COM</c> or <c>DOMAIN\user</c>.</summary>
    public string UserName { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    internal override bool IsValid() => base.IsValid() && UserName.Length > 0 && Password.Length > 0;
}

/// <summary>Windows over WinRM. Only over HTTPS with a certificate this machine trusts.</summary>
internal sealed class WinRmOptions
{
    public const string SectionName = "WinRm";

    public int Port { get; set; } = 5986;

    /// <summary>On Linux and macOS, sign in with NTLM instead of Kerberos, for computers outside a domain.</summary>
    public bool UseNtlm { get; set; }

    public IList<WinRmCredential> Credentials { get; } = [];

    internal bool IsValid() => Port is > 0 and <= 65535 && ScanCredential.AreValid(Credentials);
}
