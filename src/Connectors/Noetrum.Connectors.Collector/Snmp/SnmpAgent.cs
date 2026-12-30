using System.Net;
using System.Net.Sockets;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Lextm.SharpSnmpLib.Security;

namespace Noetrum.Connectors.Collector.Snmp;

/// <summary>Reads values from one device. Object ids are without a leading dot.</summary>
internal interface ISnmpAgent
{
    /// <summary>The values the device has; those it doesn't are left out.</summary>
    Task<IReadOnlyDictionary<string, ISnmpData>> GetAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken);

    /// <summary>A table's column by row index.</summary>
    Task<IReadOnlyDictionary<string, ISnmpData>> GetColumnAsync(string id, CancellationToken cancellationToken);
}

/// <summary>The device doesn't answer to this credential. SNMP mostly doesn't say why.</summary>
internal sealed class SnmpNoAnswerException(string message) : Exception(message);

/// <param name="timeout">How long to wait for each answer. A request is sent twice, since UDP loses some.</param>
internal sealed class SnmpAgent(IPEndPoint endpoint, SnmpCredential credential, TimeSpan timeout) : ISnmpAgent
{
    private const int MaxRows = 2000;
    private const int RowsPerRequest = 20;
    private const Levels Secured = Levels.Authentication | Levels.Privacy;

    private readonly IPrivacyProvider? _privacy = credential.Version == SnmpVersion.V3 ? CreatePrivacy(credential) : null;

    /// <summary>The device's engine id and clock, which signed messages carry.</summary>
    private ISnmpMessage? _engine;

    public async Task<IReadOnlyDictionary<string, ISnmpData>> GetAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, ISnmpData>(StringComparer.Ordinal);
        foreach (var batch in ids.Chunk(10))
        {
            foreach (var variable in await SendAsync(batch, bulk: false, cancellationToken))
            {
                if (HasValue(variable))
                {
                    values[variable.Id.ToString()] = variable.Data;
                }
            }
        }

        return values;
    }

    public async Task<IReadOnlyDictionary<string, ISnmpData>> GetColumnAsync(string id, CancellationToken cancellationToken)
    {
        var rows = new Dictionary<string, ISnmpData>(StringComparer.Ordinal);
        var (prefix, next) = ($"{id}.", id);
        while (rows.Count < MaxRows)
        {
            var before = rows.Count;
            foreach (var variable in await SendAsync([next], bulk: true, cancellationToken))
            {
                next = variable.Id.ToString();

                // A device that repeats itself would otherwise keep this going forever.
                if (!HasValue(variable) || !next.StartsWith(prefix, StringComparison.Ordinal) || !rows.TryAdd(next[prefix.Length..], variable.Data))
                {
                    return rows;
                }
            }

            if (rows.Count == before)
            {
                break;
            }
        }

        return rows;
    }

    private static bool HasValue(Variable variable) => variable.Data.TypeCode is not (SnmpType.NoSuchObject or SnmpType.NoSuchInstance or SnmpType.EndOfMibView or SnmpType.Null);

    private async Task<IList<Variable>> SendAsync(IReadOnlyList<string> ids, bool bulk, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (_privacy is not null)
            {
                _engine ??= await WithTimeoutAsync(async ct => await Messenger.GetNextDiscovery(SnmpType.GetRequestPdu).GetResponseAsync(endpoint, ct), cancellationToken);
            }

            var reply = await WithTimeoutAsync(ct => CreateRequest([.. ids.Select(i => new Variable(new ObjectIdentifier(i)))], bulk).GetResponseAsync(endpoint, ct), cancellationToken);
            if (reply.TypeCode() == SnmpType.ReportPdu)
            {
                // Clocks drift apart, and the report then has the device's.
                if (attempt == 0 && reply.Variables() is [var reason, ..] && reason.Id == Messenger.NotInTimeWindow)
                {
                    _engine = reply;
                    continue;
                }

                throw new SnmpNoAnswerException("The device refused the user name or passwords.");
            }

            // Anyone can answer without a signature.
            if (_privacy is not null && (reply.Header.SecurityLevel & Secured) != Secured)
            {
                throw new SnmpNoAnswerException("The answer wasn't signed and encrypted.");
            }

            // An error answers the whole request; what the device lacks comes back as a value that says so.
            return reply.TypeCode() == SnmpType.ResponsePdu && reply.Pdu().ErrorStatus.ToInt32() == 0 ? reply.Variables() : [];
        }
    }

    private ISnmpMessage CreateRequest(List<Variable> variables, bool bulk)
    {
        if (_privacy is null)
        {
            var community = new OctetString(credential.Community);
            return bulk
                ? new GetBulkRequestMessage(Messenger.NextRequestId, VersionCode.V2, community, 0, RowsPerRequest, variables)
                : new GetRequestMessage(Messenger.NextRequestId, VersionCode.V2, community, variables);
        }

        var user = new OctetString(credential.UserName);
        return bulk
            ? new GetBulkRequestMessage(VersionCode.V3, Messenger.NextMessageId, Messenger.NextRequestId, user, OctetString.Empty, 0, RowsPerRequest, variables, _privacy, Messenger.MaxMessageSize, _engine!)
            : new GetRequestMessage(VersionCode.V3, Messenger.NextMessageId, Messenger.NextRequestId, user, OctetString.Empty, variables, _privacy, Messenger.MaxMessageSize, _engine!);
    }

    private async Task<T> WithTimeoutAsync<T>(Func<CancellationToken, Task<T>> send, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout);
            try
            {
                return await send(limit.Token);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is OperationCanceledException or SocketException or Lextm.SharpSnmpLib.Messaging.TimeoutException)
            {
                if (attempt == 1 || ex is SocketException)
                {
                    throw new SnmpNoAnswerException("No answer.");
                }
            }
        }
    }

    private static IPrivacyProvider CreatePrivacy(SnmpCredential credential)
    {
        var password = new OctetString(credential.AuthenticationPassword);
        IAuthenticationProvider authentication = credential.Authentication switch
        {
            SnmpAuthentication.Sha384 => new SHA384AuthenticationProvider(password),
            SnmpAuthentication.Sha512 => new SHA512AuthenticationProvider(password),
#pragma warning disable CS0618 // Old, but as a keyed hash not broken, and all that many older devices have. It has to be chosen.
            SnmpAuthentication.Sha1 => new SHA1AuthenticationProvider(password),
#pragma warning restore CS0618
            _ => new SHA256AuthenticationProvider(password),
        };
        var secret = new OctetString(credential.EncryptionPassword);
        return credential.Encryption switch
        {
            SnmpEncryption.Aes192 => new AES192PrivacyProvider(secret, authentication),
            SnmpEncryption.Aes256 => new AES256PrivacyProvider(secret, authentication),
            _ => new AESPrivacyProvider(secret, authentication),
        };
    }
}
