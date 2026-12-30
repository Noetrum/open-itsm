using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Noetrum.Connectors.Collector;

/// <summary>A device didn't accept a credential.</summary>
internal sealed class CredentialRefusedException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>
/// Keeps a wrong password from locking the account: many directories do that after a few refusals, and a scan would try it on hundreds of
/// devices at once. Until a password has worked in this run it's tried on one device at a time, and given up after a few refusals.
/// </summary>
internal sealed partial class PasswordGuard(ILogger<PasswordGuard> logger) : IDisposable
{
    public const int MaxRefusals = 3;

    private readonly ConcurrentDictionary<string, Password> _passwords = new(StringComparer.OrdinalIgnoreCase);

    public void Dispose()
    {
        foreach (var password in _passwords.Values)
        {
            password.Turn.Dispose();
        }
    }

    /// <summary>Runs the attempt, or returns null when the password has been given up.</summary>
    /// <param name="attempt">Throws <see cref="CredentialRefusedException"/> when the device refuses the password.</param>
    public async Task<T?> TryAsync<T>(string password, Func<Task<T?>> attempt, CancellationToken cancellationToken)
        where T : class
    {
        var state = _passwords.GetOrAdd(password, _ => new Password());
        if (!state.Works)
        {
            await state.Turn.WaitAsync(cancellationToken);
            try
            {
                if (state.Refusals >= MaxRefusals)
                {
                    return null;
                }

                if (!state.Works)
                {
                    var result = await attempt();
                    state.Works |= result is not null;
                    return result;
                }
            }
            catch (CredentialRefusedException)
            {
                if (++state.Refusals == MaxRefusals)
                {
                    LogGivenUp(logger, password, MaxRefusals);
                }

                throw;
            }
            finally
            {
                state.Turn.Release();
            }
        }

        return await attempt();
    }

    [LoggerMessage(EventId = 330, Level = LogLevel.Error, Message = "{Credential} was refused by {Count} devices and accepted by none, so it isn't tried again in this run, in case that locks the account. Check the password and the addresses it's for")]
    private static partial void LogGivenUp(ILogger logger, string credential, int count);

    private sealed class Password
    {
        public SemaphoreSlim Turn { get; } = new(1, 1);

        public volatile bool Works;

        public int Refusals { get; set; }
    }
}
