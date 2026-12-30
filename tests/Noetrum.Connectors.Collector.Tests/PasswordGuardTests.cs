using Microsoft.Extensions.Logging.Abstractions;

namespace Noetrum.Connectors.Collector.Tests;

public sealed class PasswordGuardTests : IDisposable
{
    private readonly PasswordGuard _guard = new(NullLogger<PasswordGuard>.Instance);
    private int _attempts;

    public void Dispose() => _guard.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<string?> TryAsync(string? result)
    {
        try
        {
            return await _guard.TryAsync("p", async () =>
            {
                Interlocked.Increment(ref _attempts);
                await Task.Yield();
                return result ?? throw new CredentialRefusedException("no");
            }, Ct);
        }
        catch (CredentialRefusedException)
        {
            return "refused";
        }
    }

    [Fact]
    public async Task A_wrong_password_is_given_up_however_many_devices_are_scanned_at_once()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() => TryAsync(null), Ct)));
        Assert.Equal(PasswordGuard.MaxRefusals, _attempts);
        Assert.Equal(47, results.Count(r => r is null));
    }

    [Fact]
    public async Task A_password_that_worked_is_not_given_up()
    {
        Assert.Equal("refused", await TryAsync(null));
        Assert.Equal("ok", await TryAsync("ok"));
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal("refused", await TryAsync(null));
        }

        Assert.Equal("ok", await TryAsync("ok"));
    }
}
