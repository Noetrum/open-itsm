using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Connectors.Collector.Snmp;
using Noetrum.Connectors.Collector.Ssh;
using Noetrum.Connectors.Collector.WinRm;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Collector;

internal static class CollectorExtensions
{
    public static IServiceCollection AddCollector(this IServiceCollection services)
    {
        services.AddOptions<ScanOptions>().BindConfiguration(ScanOptions.SectionName)
            .Validate(o => o.IsValid(), $"Scan:Targets needs networks (10.0.0.0/24), ranges (10.0.0.10-10.0.0.20) or addresses, at most {ScanOptions.MaxAddresses} addresses together; Scan:Exclude takes the same. Scan:Interval must be between 5 minutes and 1 day, and the other Scan settings within the limits in the admin guide.")
            .ValidateOnStart();
        services.AddOptions<TypeOptions>().BindConfiguration(TypeOptions.SectionName);
        services.AddOptions<SnmpOptions>().BindConfiguration(SnmpOptions.SectionName)
            .Validate(o => o.IsValid(), "Each of Snmp:Credentials needs its own Name, valid Targets if any, and for V3 a UserName with an AuthenticationPassword and EncryptionPassword of at least 8 characters, or for V2c a Community.")
            .ValidateOnStart();
        services.AddOptions<SshOptions>().BindConfiguration(SshOptions.SectionName)
            .Validate(o => o.IsValid(), "Each of Ssh:Credentials needs its own Name, valid Targets if any, a UserName, and either a PrivateKeyFile or a Password.")
            .ValidateOnStart();
        services.AddOptions<WinRmOptions>().BindConfiguration(WinRmOptions.SectionName)
            .Validate(o => o.IsValid(), "Each of WinRm:Credentials needs its own Name, valid Targets if any, a UserName and a Password.")
            .ValidateOnStart();

        services.AddNoetrumClient();
        services.TryAddSingleton<DeviceIdStore>();
        services.TryAddSingleton<KnownHosts>();
        services.TryAddSingleton<NetworkTools>();

        // Per run, so a password that was given up is tried again in the next one.
        services.TryAddScoped<PasswordGuard>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IDeviceProbe, WinRmProbe>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IDeviceProbe, SshProbe>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IDeviceProbe, SnmpProbe>());
        services.TryAddScoped<DeviceReporter>();
        services.TryAddScoped<NetworkScanner>();
        services.TryAddScoped<CollectorSync>();
        services.TryAddScoped<IConnectorSync>(sp => sp.GetRequiredService<CollectorSync>());
        services.AddHostedService<SyncWorker<ScanOptions>>();
        return services;
    }
}
