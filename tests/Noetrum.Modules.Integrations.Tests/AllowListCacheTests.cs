using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Modules.Integrations.Application;

namespace Noetrum.Modules.Integrations.Tests;

public sealed class AllowListCacheTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-25T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private readonly CountingStore _store = new();
    private readonly ServiceProvider _services;
    private readonly AllowListCache _cache;

    public AllowListCacheTests()
    {
        _services = new ServiceCollection().AddScoped<IAllowListStore>(_ => _store).BuildServiceProvider();
        var options = new OptionsMonitorStub(new IntegrationsOptions { AllowListRefreshInterval = TimeSpan.FromSeconds(30) });
        _cache = new AllowListCache(_services.GetRequiredService<IServiceScopeFactory>(), _time, options);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _cache.Dispose();
        _services.Dispose();
    }

    [Fact]
    public async Task Snapshots_are_reused_until_the_refresh_interval_passes()
    {
        await _cache.GetAsync(Ct);
        _time.Advance(TimeSpan.FromSeconds(29));
        await _cache.GetAsync(Ct);
        Assert.Equal(1, _store.Loads);

        _time.Advance(TimeSpan.FromSeconds(1));
        await _cache.GetAsync(Ct);
        Assert.Equal(2, _store.Loads);
    }

    [Fact]
    public async Task Invalidate_forces_the_next_request_to_reload()
    {
        await _cache.GetAsync(Ct);
        _cache.Invalidate();
        await _cache.GetAsync(Ct);

        Assert.Equal(2, _store.Loads);
    }

    [Fact]
    public async Task A_snapshot_loaded_across_a_change_is_used_once_but_not_cached()
    {
        _store.DuringLoad = _cache.Invalidate;
        await _cache.GetAsync(Ct);
        _store.DuringLoad = null;

        await _cache.GetAsync(Ct);
        await _cache.GetAsync(Ct);

        Assert.Equal(2, _store.Loads);
    }

    [Fact]
    public async Task Load_failures_propagate_instead_of_allowing_everything()
    {
        _store.Failure = new InvalidOperationException("database down");

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await _cache.GetAsync(Ct));

        _store.Failure = null;
        Assert.NotNull(await _cache.GetAsync(Ct));
    }

    [Fact]
    public async Task Concurrent_requests_share_one_load()
    {
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => _cache.GetAsync(Ct).AsTask()));

        Assert.Equal(1, _store.Loads);
    }

    private sealed class CountingStore : IAllowListStore
    {
        private int _loads;

        public int Loads => _loads;

        public Action? DuringLoad { get; set; }

        public Exception? Failure { get; set; }

        public async Task<AllowListSnapshot> LoadAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _loads);
            await Task.Yield();
            DuringLoad?.Invoke();
            return Failure is null ? AllowListSnapshot.Empty : throw Failure;
        }
    }

    private sealed class OptionsMonitorStub(IntegrationsOptions value) : IOptionsMonitor<IntegrationsOptions>
    {
        public IntegrationsOptions CurrentValue => value;

        public IntegrationsOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<IntegrationsOptions, string?> listener) => null;
    }
}
