using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Application;

namespace Noetrum.Testing;

/// <summary>
/// TestServer leaves <c>RemoteIpAddress</c> null. This gives every request one: <c>X-Test-Remote-IP</c> if
/// sent, otherwise <see cref="DefaultAddress"/>. Runs before the whole pipeline, like a real socket would.
/// </summary>
internal sealed class TestRemoteAddressStartupFilter : IStartupFilter
{
    public const string Header = "X-Test-Remote-IP";
    public static readonly IPAddress DefaultAddress = IPAddress.Loopback;

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            context.Connection.RemoteIpAddress = IPAddress.TryParse(context.Request.Headers[Header].ToString(), out var address)
                ? address
                : DefaultAddress;
            return nextMiddleware(context);
        });
        next(app);
    };
}

/// <summary>Allow lists for tests without a database.</summary>
internal sealed class InMemoryAllowListStore(IReadOnlyList<string> origins, IReadOnlyList<KeyValuePair<string, string>> networks) : IAllowListStore
{
    public Task<AllowListSnapshot> LoadAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new AllowListSnapshot(origins, networks.Select(n => KeyValuePair.Create(n.Key, IPNetwork.Parse(n.Value)))));
}

/// <summary>Registered integration clients for tests without a database.</summary>
internal sealed class InMemoryServiceClientSource(IReadOnlyList<ServiceClient> clients) : IServiceClientSource
{
    public ValueTask<ServiceClient?> FindAsync(string clientId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(clients.FirstOrDefault(c => string.Equals(c.ClientId, clientId, StringComparison.Ordinal)));
}
