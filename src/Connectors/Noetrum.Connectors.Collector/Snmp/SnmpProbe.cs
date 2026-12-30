using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Collector.Snmp;

/// <summary>Reads switches, routers, firewalls, printers and whatever else answers to SNMP.</summary>
internal sealed partial class SnmpProbe(IOptions<SnmpOptions> options, IOptions<ScanOptions> scan, ILogger<SnmpProbe> logger) : IDeviceProbe
{
    public int Rank => 3;

    public async Task<Finding?> ReadAsync(IPAddress address, CancellationToken cancellationToken)
    {
        foreach (var credential in options.Value.Credentials.Where(c => c.AppliesTo(address)))
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(scan.Value.DeviceTimeout);
            try
            {
                var finding = await SnmpFacts.ReadAsync(new SnmpAgent(new IPEndPoint(address, options.Value.Port), credential, scan.Value.ConnectTimeout), limit.Token);
                LogRead(logger, address, credential.Name);
                return finding;
            }
            catch (SnmpNoAnswerException ex)
            {
                LogNoAnswer(logger, address, credential.Name, ex.Message);
            }
        }

        return null;
    }

    [LoggerMessage(EventId = 340, Level = LogLevel.Debug, Message = "Read {Address} over SNMP with {Credential}")]
    private static partial void LogRead(ILogger logger, IPAddress address, string credential);

    [LoggerMessage(EventId = 341, Level = LogLevel.Debug, Message = "{Address} doesn't answer to SNMP with {Credential}: {Reason}")]
    private static partial void LogNoAnswer(ILogger logger, IPAddress address, string credential, string reason);
}
