using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Noetrum.Persistence;

/// <summary>Reads rows and locks them until the current transaction ends, so nobody else changes or claims them meanwhile.</summary>
public static class LockedRows
{
    /// <summary>
    /// Takes the next rows of a queue, passing over those another worker has locked, so several workers can share it.
    /// </summary>
    /// <param name="context">The context whose transaction holds the locks.</param>
    /// <param name="condition">A SQL condition on the entity's columns. It has to include the filter of the index that ends in <paramref name="orderBy"/>. Values in it are sent as parameters.</param>
    /// <param name="orderBy">The column that says which row is next. Written into the SQL, so never from input.</param>
    /// <param name="limit">The most rows to take.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public static Task<List<TEntity>> ClaimAsync<TEntity>(
        this DbContext context, FormattableString condition, string orderBy, int limit, CancellationToken cancellationToken)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(condition);
        var top = string.Create(CultureInfo.InvariantCulture, $"{{{condition.ArgumentCount}}}");
        // SQL Server locks each row it reads, not only those it returns. Without the index it would read the whole queue
        // to sort it, and leave nothing for the next worker.
        var sql = context.Database.IsSqlServer()
            ? $"SELECT TOP ({top}) {Source<TEntity>(context, $"WITH (UPDLOCK, ROWLOCK, READPAST, INDEX({QueueIndex<TEntity>(context, orderBy)}))")} WHERE {condition.Format} ORDER BY {orderBy}"
            : $"SELECT {Source<TEntity>(context)} WHERE {condition.Format} ORDER BY {orderBy} LIMIT {top} FOR UPDATE SKIP LOCKED";
        return QueryAsync<TEntity>(context, sql, [.. condition.GetArguments(), limit], cancellationToken);
    }

    /// <summary>Reads the row with this id, after waiting for whoever has it locked.</summary>
    public static async Task<TEntity> LockAsync<TEntity>(this DbContext context, Guid id, CancellationToken cancellationToken)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(context);
        var sql = context.Database.IsSqlServer()
            ? $"SELECT {Source<TEntity>(context, "WITH (UPDLOCK, ROWLOCK)")} WHERE t.id = {{0}}"
            : $"SELECT {Source<TEntity>(context)} WHERE t.id = {{0}} FOR UPDATE";
        object key = context.Database.IsSqlServer() ? id.ToByteArray(bigEndian: true) : id;
        return (await QueryAsync<TEntity>(context, sql, [key], cancellationToken)).Single();
    }

    // Not composed further: SQL Server allows neither TOP with ORDER BY nor hints to survive being a subquery as meant here.
    private static Task<List<TEntity>> QueryAsync<TEntity>(DbContext context, string sql, object?[] arguments, CancellationToken cancellationToken)
        where TEntity : class => context.Set<TEntity>().FromSqlRaw(sql, arguments!).ToListAsync(cancellationToken);

    private static string QueueIndex<TEntity>(DbContext context, string orderBy) =>
        context.Model.FindEntityType(typeof(TEntity))?.GetIndexes().FirstOrDefault(i => i.Properties[^1].GetColumnName() == orderBy)?.GetDatabaseName()
            ?? throw new InvalidOperationException($"{typeof(TEntity).Name} needs an index that ends in {orderBy} to be used as a queue.");

    /// <summary>The columns and table, named by the model, so they never come from input.</summary>
    private static string Source<TEntity>(DbContext context, string hint = "")
    {
        var entity = context.Model.FindEntityType(typeof(TEntity))
            ?? throw new InvalidOperationException($"{typeof(TEntity).Name} isn't mapped by {context.GetType().Name}.");

        // PostgreSQL's row version is a system column, which * leaves out.
        var version = context.Database.IsNpgsql() && entity.GetProperties().Any(p => p.GetColumnName() == "xmin") ? ", t.xmin" : "";
        return $"t.*{version} FROM {entity.GetSchema()}.{entity.GetTableName()} AS t {hint}".TrimEnd();
    }
}
