using Microsoft.Extensions.Hosting;

namespace Noetrum.Authorization;

/// <summary>Builds the catalog at startup so duplicate permissions or invalid built-in roles stop the app immediately.</summary>
internal sealed class PermissionCatalogStartupCheck(IServiceProvider services) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _ = services.GetService(typeof(PermissionCatalog));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
