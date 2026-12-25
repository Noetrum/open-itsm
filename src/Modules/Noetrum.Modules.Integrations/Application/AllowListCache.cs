using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// Per-instance cache of the allow lists, refreshed after <see cref="IntegrationsOptions.AllowListRefreshInterval"/>
/// and dropped immediately when this instance changes them. If the lists can't be loaded the request
/// fails rather than proceeding with nothing checked.
/// </summary>
public sealed class AllowListCache(IServiceScopeFactory scopes, TimeProvider timeProvider, IOptionsMonitor<IntegrationsOptions> options) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Entry? _entry;
    private long _version;

    public async ValueTask<AllowListSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        if (Fresh(Volatile.Read(ref _entry)) is { } cached)
        {
            return cached;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (Fresh(Volatile.Read(ref _entry)) is { } loadedMeanwhile)
            {
                return loadedMeanwhile;
            }

            var version = Interlocked.Read(ref _version);
            var loadedAt = timeProvider.GetUtcNow();
            AllowListSnapshot snapshot;
            await using (var scope = scopes.CreateAsyncScope())
            {
                snapshot = await scope.ServiceProvider.GetRequiredService<IAllowListStore>().LoadAsync(cancellationToken);
            }

            // A change during the load may not be in this snapshot: use it for this request, don't cache it.
            if (Interlocked.Read(ref _version) == version)
            {
                Volatile.Write(ref _entry, new Entry(snapshot, loadedAt));
            }

            return snapshot;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Called after every change so this instance never serves a list older than the change.</summary>
    public void Invalidate()
    {
        Interlocked.Increment(ref _version);
        Volatile.Write(ref _entry, null);
    }

    public void Dispose() => _gate.Dispose();

    private AllowListSnapshot? Fresh(Entry? entry) =>
        entry is not null && timeProvider.GetUtcNow() - entry.LoadedAt < options.CurrentValue.AllowListRefreshInterval ? entry.Snapshot : null;

    private sealed record Entry(AllowListSnapshot Snapshot, DateTimeOffset LoadedAt);
}
