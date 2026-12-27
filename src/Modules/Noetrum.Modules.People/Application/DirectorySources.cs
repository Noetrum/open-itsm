using Noetrum.Authorization;

namespace Noetrum.Modules.People.Application;

/// <summary>The integrations that keep people and groups current from a directory.</summary>
internal static class DirectorySources
{
    /// <summary>Whether the integration is still registered and enabled. Once it isn't, others may take over what it synced.</summary>
    public static async Task<bool> IsEnabledAsync(this IEnumerable<IServiceClientSource> clients, string clientId, CancellationToken cancellationToken)
    {
        foreach (var client in clients)
        {
            if (await client.FindAsync(clientId, cancellationToken) is not null)
            {
                return true;
            }
        }

        return false;
    }
}
