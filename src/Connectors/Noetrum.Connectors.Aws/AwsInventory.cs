using Amazon.EC2;
using Amazon.EC2.Model;
using Amazon.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Client.Models;
using Noetrum.Connectors.Devices;

namespace Noetrum.Connectors.Aws;

/// <summary>The EC2 instances in one or more AWS accounts.</summary>
internal sealed partial class AwsInventory(AwsClients aws, IOptions<AwsOptions> options, ILogger<AwsInventory> logger) : IInventory
{
    private const int PageSize = 1000;

    /// <summary>The most types AWS returns at once, and fewer than the 200 values it takes in a filter.</summary>
    private const int TypesPageSize = 100;

    /// <summary>An account or region that can't be read ends the run: without it, its instances would count as gone.</summary>
    public async Task<Inventory> ReadAsync(CancellationToken cancellationToken)
    {
        var devices = new List<DiscoveredDevice>();
        await foreach (var account in aws.GetAccountsAsync(cancellationToken))
        {
            foreach (var region in await GetRegionsAsync(account, cancellationToken))
            {
                devices.AddRange(await ReadRegionAsync(account, region, cancellationToken));
            }
        }

        // Two roles can lead to the same account.
        return Inventory.Of([.. devices.DistinctBy(d => d.ExternalId)]);
    }

    private async Task<IReadOnlyList<string>> GetRegionsAsync(AWSCredentials account, CancellationToken cancellationToken)
    {
        if (options.Value.Regions.Count > 0)
        {
            return [.. options.Value.Regions.Distinct(StringComparer.Ordinal)];
        }

        using var ec2 = aws.Ec2(account, options.Value.HomeRegion);

        // Only those enabled in the account, unless asked for all.
        var response = await ec2.DescribeRegionsAsync(new DescribeRegionsRequest(), cancellationToken);
        return response.Regions is { Count: > 0 } regions ? [.. regions.Select(r => r.RegionName)] : throw new InvalidDataException("AWS returned no regions.");
    }

    private async Task<IReadOnlyList<DiscoveredDevice>> ReadRegionAsync(AWSCredentials account, string region, CancellationToken cancellationToken)
    {
        using var ec2 = aws.Ec2(account, region);
        var instances = new List<Instance>();
        await foreach (var page in ec2.Paginators.DescribeInstances(new DescribeInstancesRequest { MaxResults = PageSize }).Responses.WithCancellation(cancellationToken))
        {
            instances.AddRange((page.Reservations ?? []).SelectMany(r => r.Instances ?? []).Where(Exists));
        }

        LogRead(logger, instances.Count, region);
        if (instances.Count == 0)
        {
            return [];
        }

        var memory = await GetMemoryAsync(ec2, [.. instances.Select(i => i.InstanceType.Value).Distinct(StringComparer.Ordinal)], cancellationToken);
        var disks = await GetDisksAsync(ec2, cancellationToken);
        return [.. instances.Select(i => ToDevice(i, memory.GetValueOrDefault(i.InstanceType.Value), disks.GetValueOrDefault(i.InstanceId), options.Value.ServerType))];
    }

    /// <summary>In MiB, by instance type.</summary>
    private static async Task<Dictionary<string, long>> GetMemoryAsync(IAmazonEC2 ec2, IReadOnlyList<string> types, CancellationToken cancellationToken)
    {
        var memory = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var some in types.Chunk(TypesPageSize))
        {
            // A filter skips a type AWS no longer describes; asking for it by name would be an error.
            var request = new DescribeInstanceTypesRequest { MaxResults = TypesPageSize, Filters = [new Filter("instance-type", [.. some])] };
            await foreach (var page in ec2.Paginators.DescribeInstanceTypes(request).Responses.WithCancellation(cancellationToken))
            {
                foreach (var type in page.InstanceTypes ?? [])
                {
                    memory[type.InstanceType.Value] = type.MemoryInfo?.SizeInMiB ?? 0;
                }
            }
        }

        return memory;
    }

    /// <summary>The size of the attached EBS volumes together, by instance id.</summary>
    private static async Task<Dictionary<string, long>> GetDisksAsync(IAmazonEC2 ec2, CancellationToken cancellationToken)
    {
        var disks = new Dictionary<string, long>(StringComparer.Ordinal);
        await foreach (var page in ec2.Paginators.DescribeVolumes(new DescribeVolumesRequest { MaxResults = PageSize }).Responses.WithCancellation(cancellationToken))
        {
            foreach (var volume in page.Volumes ?? [])
            {
                // A volume can be attached to several instances, and to things that aren't instances.
                foreach (var attachment in (volume.Attachments ?? []).Where(a => a.InstanceId is not null))
                {
                    disks[attachment.InstanceId] = disks.GetValueOrDefault(attachment.InstanceId) + (volume.Size ?? 0);
                }
            }
        }

        return disks;
    }

    /// <summary>AWS lists an instance for about an hour after it was terminated.</summary>
    private static bool Exists(Instance instance) =>
        instance.State?.Name != InstanceStateName.Terminated && instance.State?.Name != InstanceStateName.ShuttingDown;

    internal static DiscoveredDevice ToDevice(Instance instance, long memoryMib, long diskGb, string type)
    {
        var model = instance.InstanceType.Value;
        var network = (instance.NetworkInterfaces ?? []).OrderBy(n => n.Attachment?.NetworkCardIndex ?? 0).ThenBy(n => n.Attachment?.DeviceIndex ?? int.MaxValue).FirstOrDefault();
        return new DiscoveredDevice
        {
            ExternalId = $"aws:{instance.InstanceId}",
            TypeKey = type,
            Name = Known((instance.Tags ?? []).FirstOrDefault(t => t.Key == "Name")?.Value) ?? instance.InstanceId,
            Manufacturer = "Amazon EC2",
            Model = model,
            OperatingSystem = OperatingSystem(instance, model),
            IpAddress = Known(instance.PrivateIpAddress) ?? Known(instance.Ipv6Address),
            MacAddress = Known(network?.MacAddress),
            CpuCores = instance.CpuOptions?.CoreCount is > 0 and var cores ? cores : null,
            MemoryGb = memoryMib >= 1024 ? (long)Math.Round(memoryMib / 1024.0) : null,
            DiskGb = diskGb > 0 ? diskGb : null,

            // On bare metal the instance is the whole computer.
            IsVirtual = !model.Contains(".metal", StringComparison.Ordinal),
        };
    }

    /// <summary>AWS knows what's billed, such as <c>Windows with SQL Server Standard</c>, rather than what's installed.</summary>
    private static string? OperatingSystem(Instance instance, string model)
    {
        if (model.StartsWith("mac", StringComparison.Ordinal))
        {
            return "macOS";
        }

        if (instance.Platform == PlatformValues.Windows)
        {
            return "Windows";
        }

        var billed = Known(instance.PlatformDetails)?.Split(" with ")[0];
        return billed == "Linux/UNIX" ? "Linux" : billed;
    }

    private static string? Known(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [LoggerMessage(EventId = 560, Level = LogLevel.Information, Message = "Read {Count} instances in {Region}")]
    private static partial void LogRead(ILogger logger, int count, string region);
}
