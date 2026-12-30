using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Noetrum.Connectors.Collector.Ssh;

namespace Noetrum.Connectors.Collector.Tests;

public sealed class KnownHostsTests : IDisposable
{
    private static readonly IPAddress Host = IPAddress.Parse("10.0.0.5");
    private static readonly byte[] Key = [1, 2, 3];
    private static readonly byte[] Other = [4, 5, 6];
    private readonly string _directory = Directory.CreateTempSubdirectory("collector-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string FilePath => Path.Combine(_directory, "known_hosts");

    private KnownHosts Create(bool trustNew = false, int port = 22) => new(
        Options.Create(new SshOptions { TrustNewHosts = trustNew, Port = port }), Options.Create(new ScanOptions { StatePath = _directory }), NullLogger<KnownHosts>.Instance);

    [Fact]
    public void New_hosts_are_refused_unless_they_are_to_be_trusted()
    {
        using var strict = Create();
        Assert.Equal(HostKeyVerdict.Unknown, strict.Check(Host, "ssh-ed25519", Key));
        Assert.False(File.Exists(FilePath));

        using var trusting = Create(trustNew: true);
        Assert.Equal(HostKeyVerdict.Trusted, trusting.Check(Host, "ssh-ed25519", Key));
        Assert.Equal(HostKeyVerdict.Changed, trusting.Check(Host, "ssh-ed25519", Other));
        Assert.Equal(HostKeyVerdict.Trusted, strict.Check(Host, "ssh-ed25519", Key));
    }

    [Fact]
    public async Task Reads_what_ssh_keyscan_writes()
    {
        await File.WriteAllTextAsync(FilePath, $"""
            # 10.0.0.5:22 SSH-2.0-OpenSSH_9.6
            db1,10.0.0.5 ssh-ed25519 {Convert.ToBase64String(Key)} comment
            10.0.0.6 ssh-rsa {Convert.ToBase64String(Other)}
            |1|abc=|def= ssh-rsa AAAA
            @revoked * ssh-rsa {Convert.ToBase64String(Other)}
            """, TestContext.Current.CancellationToken);
        using var hosts = Create(trustNew: true);
        Assert.Equal(["ssh-ed25519"], await hosts.FindTypesAsync(Host, TestContext.Current.CancellationToken));
        Assert.Equal(HostKeyVerdict.Trusted, hosts.Check(Host, "ssh-ed25519", Key));
        Assert.Equal(HostKeyVerdict.Revoked, hosts.Check(IPAddress.Parse("10.0.0.6"), "ssh-rsa", Other));
        Assert.Equal(HostKeyVerdict.Revoked, hosts.Check(IPAddress.Parse("10.0.0.7"), "ssh-rsa", Other));
    }

    [Fact]
    public void Another_port_is_another_host()
    {
        using var usual = Create(trustNew: true);
        usual.Check(Host, "ssh-ed25519", Key);
        using var strict = Create(port: 2222);
        Assert.Equal(HostKeyVerdict.Unknown, strict.Check(Host, "ssh-ed25519", Key));
    }
}
