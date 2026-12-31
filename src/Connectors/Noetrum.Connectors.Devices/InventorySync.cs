using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Client.Models;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Devices;

/// <summary>A system that keeps a list of devices itself, such as a cloud or a device manager.</summary>
internal interface IInventory
{
    /// <summary>All of its devices in scope. Anything that makes the list incomplete must throw, since what's not in it counts as gone.</summary>
    Task<Inventory> ReadAsync(CancellationToken cancellationToken);
}

/// <param name="Software">What's installed, by external id, for the devices where that's known.</param>
internal sealed record Inventory(IReadOnlyList<DiscoveredDevice> Devices, IReadOnlyDictionary<string, IReadOnlyList<SoftwareEntry>> Software)
{
    public static Inventory Of(IReadOnlyList<DiscoveredDevice> devices) => new(devices, new Dictionary<string, IReadOnlyList<SoftwareEntry>>(StringComparer.Ordinal));
}

internal sealed class InventoryOptions : ScheduleOptions
{
    /// <summary>Whether items of devices that are gone become Inactive, or are only marked.</summary>
    public bool MakeMissingInactive { get; set; } = true;

    /// <summary>The share of known devices one run may report missing (or five, if that's more), in case access to some was lost.</summary>
    public int MaxMissingPercent { get; set; } = 10;

    /// <summary>Log what would be reported, and send nothing.</summary>
    public bool DryRun { get; set; }

    internal override bool IsValid() => base.IsValid() && MaxMissingPercent is >= 0 and <= 100;
}

/// <summary>One run: reports everything in the inventory, and what was there before and isn't now.</summary>
internal sealed partial class InventorySync(IInventory inventory, DeviceReporter reporter, IOptions<InventoryOptions> options, ILogger<InventorySync> logger) : IConnectorSync
{
    Task IConnectorSync.RunAsync(CancellationToken cancellationToken) => RunAsync(cancellationToken);

    public async Task<InventorySummary> RunAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var (devices, software) = await inventory.ReadAsync(cancellationToken);
        if (settings.DryRun)
        {
            foreach (var d in devices)
            {
                LogDryRun(logger, d.TypeKey, d.Name, d.ExternalId, d.IpAddress, d.Manufacturer, d.Model, d.OperatingSystem, d.OsVersion);
            }

            return Done(new InventorySummary(devices.Count, new ReportCounts(0, 0, 0, 0), 0, false));
        }

        // Before anything is reported, so the list is what earlier runs left.
        var known = await reporter.GetKnownAsync(cancellationToken);
        var counts = await reporter.ReportAsync(devices, software, cancellationToken);
        var present = devices.Select(d => d.ExternalId!).ToHashSet(StringComparer.Ordinal);
        List<string> gone = [.. known.Where(k => k.MissingSince is null && !present.Contains(k.ExternalId!)).Select(k => k.ExternalId!)];
        var (missing, refused) = await reporter.ReportMissingAsync(gone, known, devices.Count, settings.MaxMissingPercent, "Sync:MaxMissingPercent", settings.MakeMissingInactive, cancellationToken);
        return Done(new InventorySummary(devices.Count, counts, missing, refused));
    }

    private InventorySummary Done(InventorySummary summary)
    {
        LogDone(logger, summary);
        return summary;
    }

    [LoggerMessage(EventId = 320, Level = LogLevel.Information, Message = "Sync finished: {Summary}")]
    private static partial void LogDone(ILogger logger, InventorySummary summary);

    [LoggerMessage(EventId = 321, Level = LogLevel.Information, Message = "Would report {Type} {Name} as {ExternalId}: {Address}, {Manufacturer} {Model}, {System} {Version}")]
    private static partial void LogDryRun(ILogger logger, string? type, string? name, string? externalId, string? address, string? manufacturer, string? model, string? system, string? version);
}

/// <param name="MissingRefused">Too many devices would have been reported missing, so none were.</param>
internal sealed record InventorySummary(int Found, ReportCounts Reported, int Missing, bool MissingRefused);

internal static class InventoryExtensions
{
    /// <summary>What every connector with an inventory needs besides reading it: the Noetrum address and key, and a worker that runs the sync on its interval.</summary>
    /// <param name="httpClientName">The client for the system that's read. It gets credentials, so it follows no redirects.</param>
    public static IServiceCollection AddInventorySync<TInventory>(this IServiceCollection services, string httpClientName)
        where TInventory : class, IInventory
    {
        services.AddOptions<InventoryOptions>().BindConfiguration(ScheduleOptions.SectionName)
            .Validate(o => o.IsValid(), "Sync:Interval must be between 5 minutes and 1 day, and Sync:MaxMissingPercent between 0 and 100.")
            .ValidateOnStart();
        services.AddNoetrumClient();
        services.AddHttpClient(httpClientName, client => client.Timeout = TimeSpan.FromSeconds(60))
            .ConfigurePrimaryHttpMessageHandler(NoetrumClientExtensions.NoRedirects);
        services.TryAddTransient<DeviceReporter>();
        services.TryAddTransient<IInventory, TInventory>();
        services.TryAddTransient<InventorySync>();
        services.TryAddTransient<IConnectorSync>(sp => sp.GetRequiredService<InventorySync>());
        services.AddHostedService<SyncWorker<InventoryOptions>>();
        return services;
    }
}
