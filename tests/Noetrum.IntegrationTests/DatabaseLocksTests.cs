using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Noetrum.Persistence;

namespace Noetrum.IntegrationTests;

/// <summary>Locks in the database: who is kept out, and when they're let in again.</summary>
public sealed class DatabaseLocksTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_transaction_lock_keeps_others_out_until_the_transaction_ends()
    {
        postgres.SkipIfUnavailable();
        await using var first = Connect();
        await using var second = Connect();
        await using var holding = await first.Database.BeginTransactionAsync(Ct);
        await using var waiting = await second.Database.BeginTransactionAsync(Ct);

        await first.Database.AcquireTransactionLockAsync(1, 7, Ct);
        Assert.True(await first.Database.TryAcquireTransactionLockAsync(1, "text", Ct));

        Assert.False(await second.Database.TryAcquireTransactionLockAsync(1, 7, Ct));
        Assert.False(await second.Database.TryAcquireTransactionLockAsync(1, "text", Ct));
        Assert.True(await second.Database.TryAcquireTransactionLockAsync(2, 7, Ct));
        Assert.True(await second.Database.TryAcquireTransactionLockAsync(1, "other", Ct));

        await holding.CommitAsync(Ct);
        Assert.True(await second.Database.TryAcquireTransactionLockAsync(1, 7, Ct));
        Assert.True(await second.Database.TryAcquireTransactionLockAsync(1, "text", Ct));
    }

    [Fact]
    public async Task Waiting_for_a_named_lock_ends_when_its_holder_is_done()
    {
        postgres.SkipIfUnavailable();
        await using var first = Connect();
        await using var second = Connect();
        await using var holding = await first.Database.BeginTransactionAsync(Ct);
        await using var waiting = await second.Database.BeginTransactionAsync(Ct);
        await first.Database.AcquireTransactionLockAsync("space", "key", Ct);

        // Another key in the space is free; the same key is waited for while it's held.
        await second.Database.AcquireTransactionLockAsync("space", "other", Ct);
        var wait = second.Database.AcquireTransactionLockAsync("space", "key", Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(200), Ct);
        Assert.False(wait.IsCompleted);

        await holding.RollbackAsync(Ct);
        await wait.WaitAsync(TimeSpan.FromSeconds(30), Ct);
    }

    [Fact]
    public async Task A_session_lock_is_held_until_it_is_released()
    {
        postgres.SkipIfUnavailable();
        await using var first = Connect();
        await using var second = Connect();
        await first.Database.OpenConnectionAsync(Ct);
        await second.Database.OpenConnectionAsync(Ct);

        Assert.True(await first.Database.TryAcquireSessionLockAsync("mailbox", Ct));
        Assert.False(await second.Database.TryAcquireSessionLockAsync("mailbox", Ct));

        // One release is enough, so taking the lock ran once.
        await first.Database.ReleaseSessionLockAsync("mailbox", Ct);
        Assert.True(await second.Database.TryAcquireSessionLockAsync("mailbox", Ct));
        await second.Database.ReleaseSessionLockAsync("mailbox", Ct);
    }

    [Fact]
    public async Task An_unreachable_database_is_transient_and_a_wrong_statement_is_not()
    {
        postgres.SkipIfUnavailable();
        await using var context = Connect();
        var wrong = await Assert.ThrowsAnyAsync<DbException>(() => context.Database.ExecuteSqlAsync($"SELECT nothing FROM nowhere", Ct));
        Assert.False(DatabaseErrors.IsTransient(wrong));

        var unreachable = new DatabaseOptions
        {
            Provider = PostgresFixture.Provider,
            ConnectionString = PostgresFixture.Provider == DatabaseProvider.SqlServer
                ? "Server=127.0.0.1,1;User Id=x;Password=x;Connect Timeout=2;ConnectRetryCount=0"
                : "Host=127.0.0.1;Port=1;Timeout=2",
        };
        await using var connection = unreachable.CreateConnection();
        Assert.True(DatabaseErrors.IsTransient(await Assert.ThrowsAnyAsync<DbException>(() => connection.OpenAsync(Ct))));
    }

    private DbContext Connect()
    {
        var options = new DbContextOptionsBuilder();
        PersistenceServiceCollectionExtensions.Configure(options, PostgresFixture.Provider, postgres.ConnectionString!, "locks");
        return new DbContext(options.Options);
    }
}
