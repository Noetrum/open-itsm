using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Noetrum.Persistence;

/// <summary>Text the database can't be given. The API answers it with a bad request.</summary>
public sealed class UnusableTextException : Exception
{
    public UnusableTextException()
        : this("The text contains NUL.")
    {
    }

    public UnusableTextException(string message)
        : base(message)
    {
    }

    public UnusableTextException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Refuses statements with NUL in a text value. PostgreSQL does so itself; SQL Server would store it, and exports,
/// connectors and a later move to PostgreSQL would then trip over it.
/// </summary>
internal sealed class UnusableTextInterceptor : DbCommandInterceptor
{
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Check(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Check(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Check(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Check(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Check(command);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Check(command);
        return ValueTask.FromResult(result);
    }

    private static void Check(DbCommand command)
    {
        foreach (DbParameter parameter in command.Parameters)
        {
            if (parameter.Value is string text && text.Contains('\0', StringComparison.Ordinal))
            {
                throw new UnusableTextException();
            }
        }
    }
}
