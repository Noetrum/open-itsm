using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Noetrum.Persistence;

/// <summary>
/// Named locks held in the database, so every instance of the app agrees on them. A lock is a space (one per use) and a
/// key within it. PostgreSQL hashes text, so two keys can share a lock: callers may wait or skip needlessly, but never overlap.
/// </summary>
public static class DatabaseLocks
{
    private const int WaitForever = -1;

    /// <summary>Waits for the lock, then holds it until the current transaction ends.</summary>
    public static Task AcquireTransactionLockAsync(this DatabaseFacade database, int space, int key, CancellationToken cancellationToken) =>
        database.IsSqlServer()
            ? AppLockAsync(database, Resource(space, key), "Transaction", WaitForever, cancellationToken)
            : database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({space}, {key})", cancellationToken);

    /// <inheritdoc cref="AcquireTransactionLockAsync(DatabaseFacade, int, int, CancellationToken)"/>
    public static Task AcquireTransactionLockAsync(this DatabaseFacade database, string space, string key, CancellationToken cancellationToken) =>
        database.IsSqlServer()
            ? AppLockAsync(database, Resource(space, key), "Transaction", WaitForever, cancellationToken)
            : database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({space}), hashtext({key}))", cancellationToken);

    /// <summary>Takes the lock until the current transaction ends, or returns false at once when someone else holds it.</summary>
    public static Task<bool> TryAcquireTransactionLockAsync(this DatabaseFacade database, int space, int key, CancellationToken cancellationToken) =>
        database.IsSqlServer()
            ? AppLockAsync(database, Resource(space, key), "Transaction", 0, cancellationToken)
            : database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({space}, {key}) AS \"Value\"").SingleAsync(cancellationToken);

    /// <inheritdoc cref="TryAcquireTransactionLockAsync(DatabaseFacade, int, int, CancellationToken)"/>
    public static Task<bool> TryAcquireTransactionLockAsync(this DatabaseFacade database, int space, string key, CancellationToken cancellationToken) =>
        database.IsSqlServer()
            ? AppLockAsync(database, Resource(space, key), "Transaction", 0, cancellationToken)
            : database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({space}, hashtext({key})) AS \"Value\"").SingleAsync(cancellationToken);

    /// <summary>
    /// Takes a lock that outlives transactions, or returns false at once when someone else holds it. It belongs to the
    /// connection: open that first, keep it open, and call <see cref="ReleaseSessionLockAsync"/> before closing it.
    /// </summary>
    public static Task<bool> TryAcquireSessionLockAsync(this DatabaseFacade database, string key, CancellationToken cancellationToken) =>
        database.IsSqlServer()
            ? AppLockAsync(database, Resource("session", key), "Session", 0, cancellationToken)
            : database.SqlQuery<bool>($"SELECT pg_try_advisory_lock(hashtextextended({key}, 0)) AS \"Value\"").SingleAsync(cancellationToken);

    /// <summary>Releases a lock taken by <see cref="TryAcquireSessionLockAsync"/> on the same connection.</summary>
    public static Task ReleaseSessionLockAsync(this DatabaseFacade database, string key, CancellationToken cancellationToken) =>
        database.IsSqlServer()
            ? database.ExecuteSqlAsync($"EXEC sp_releaseapplock @Resource = {Resource("session", key)}, @LockOwner = 'Session'", cancellationToken)
            : database.ExecuteSqlAsync($"SELECT pg_advisory_unlock(hashtextextended({key}, 0))", cancellationToken);

    /// <summary>
    /// SQL Server's application lock. Returns false when a lock that isn't waited for is taken. Anything else that keeps
    /// it from being held, such as a deadlock or no transaction, throws: going on without the lock would be unsafe.
    /// </summary>
    private static async Task<bool> AppLockAsync(DatabaseFacade database, string resource, string owner, int timeout, CancellationToken cancellationToken)
    {
        // A list, because SQL that runs a procedure can't be composed into a larger query.
        var result = (await database.SqlQuery<int>(
            $"""
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = {owner}, @LockTimeout = {timeout};
            SELECT @result AS Value;
            """).ToListAsync(cancellationToken)).Single();
        return result switch
        {
            >= 0 => true,
            -1 when timeout == 0 => false,
            _ => throw new InvalidOperationException($"SQL Server couldn't grant the lock '{resource}' (sp_getapplock returned {result})."),
        };
    }

    /// <summary>SQL Server takes the name itself rather than a hash, up to 255 characters; longer ones share a lock.</summary>
    private static string Resource<TSpace, TKey>(TSpace space, TKey key) => string.Create(CultureInfo.InvariantCulture, $"noetrum:{space}:{key}") is var name && name.Length > 255 ? name[..255] : name;
}
