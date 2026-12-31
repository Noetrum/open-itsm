using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Persistence;
using Noetrum.Persistence.Outbox;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.IntegrationTests;

/// <summary>Workers sharing a queue: each takes the oldest rows nobody else holds.</summary>
public sealed class LockedRowsTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Workers_claim_different_rows_oldest_first()
    {
        postgres.SkipIfUnavailable();
        await using var factory = IntegrationFactory.Create(postgres.ConnectionString!);
        await using var scope1 = factory.Services.CreateAsyncScope();
        await using var scope2 = factory.Services.CreateAsyncScope();
        var first = scope1.ServiceProvider.GetRequiredService<OutboxDbContext>();
        var second = scope2.ServiceProvider.GetRequiredService<OutboxDbContext>();
        var start = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        foreach (var minute in new[] { 2, 0, 3, 1 })
        {
            first.EnqueueEvent("test.queued", new { minute }, start.AddMinutes(minute));
        }

        await first.SaveChangesAsync(Ct);

        await using var working = await first.Database.BeginTransactionAsync(Ct);
        await using var alsoWorking = await second.Database.BeginTransactionAsync(Ct);
        Assert.Equal([0, 1], await ClaimAsync(first, 2));
        Assert.Equal([2, 3], await ClaimAsync(second, 5));

        await working.RollbackAsync(Ct);
        Assert.Equal([0, 1, 2, 3], await ClaimAsync(second, 5));

        async Task<IEnumerable<int>> ClaimAsync(OutboxDbContext db, int limit) =>
            (await db.ClaimAsync<OutboxMessage>($"processed_at IS NULL AND type = {"test.queued"} AND occurred_at >= {start}", "occurred_at", limit, Ct))
                .Select(m => (int)(m.OccurredAt - start).TotalMinutes);
    }
}
