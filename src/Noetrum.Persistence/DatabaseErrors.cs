using System.Data.Common;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Noetrum.Persistence;

/// <summary>
/// Says what a database error means without the caller knowing which database raised it. Modules use these instead of
/// the provider's exception types and codes.
/// </summary>
public static class DatabaseErrors
{
    // SQL Server's error numbers. A broken constraint and a broken unique index are different errors there, and foreign
    // keys share theirs with check constraints.
    private const int DuplicateInIndex = 2601;
    private const int DuplicateInConstraint = 2627;
    private const int ConstraintConflict = 547;

    /// <summary>The save broke a unique index or key, usually because a concurrent request got there first.</summary>
    public static bool IsUniqueViolation(this DbUpdateException exception) => InnerOf(exception) switch
    {
        PostgresException postgres => postgres.SqlState == PostgresErrorCodes.UniqueViolation,
        SqlException sqlServer => sqlServer.Number is DuplicateInIndex or DuplicateInConstraint,
        _ => false,
    };

    /// <summary>The save referred to a row that doesn't exist, or removed one that's still referred to.</summary>
    public static bool IsForeignKeyViolation(this DbUpdateException exception) => InnerOf(exception) switch
    {
        PostgresException postgres => postgres.SqlState == PostgresErrorCodes.ForeignKeyViolation,
        SqlException sqlServer => sqlServer.Number == ConstraintConflict && !sqlServer.Message.Contains("CHECK constraint", StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>Whether the constraint or unique index the save broke is <paramref name="name"/>.</summary>
    public static bool Violates(this DbUpdateException exception, string name) => InnerOf(exception) switch
    {
        PostgresException postgres => postgres.ConstraintName == name,
        // Only the message names it, in quotes.
        SqlException { Number: DuplicateInIndex or DuplicateInConstraint or ConstraintConflict } sqlServer =>
            sqlServer.Message.Contains($"'{name}'", StringComparison.Ordinal) || sqlServer.Message.Contains($"\"{name}\"", StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>
    /// The database can't store or compare text in the statement, such as NUL. EF Core wraps the database's error when
    /// saving, but not when querying, so this accepts either. For SQL Server, <see cref="UnusableTextInterceptor"/> finds it first.
    /// </summary>
    public static bool IsUnusableText(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return (exception as UnusableTextException ?? exception.InnerException as UnusableTextException) is not null
            || CodeOf(exception) is PostgresErrorCodes.CharacterNotInRepertoire or PostgresErrorCodes.UntranslatableCharacter;
    }

    /// <summary>
    /// The database refused or failed this one statement or save, so work on other records can go on. EF Core puts failures that
    /// may pass, such as a deadlock or timeout, inside an <see cref="InvalidOperationException"/>. Text the database can't hold
    /// isn't one of these: that's a mistake in the request, and trying again can't help.
    /// </summary>
    public static bool IsFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return !IsUnusableText(exception)
            && (exception is DbUpdateException or DbException
                || exception is InvalidOperationException { InnerException: DbUpdateException or DbException });
    }

    /// <summary>
    /// The database couldn't be reached or gave up for now, so the same statement may work later. SQL Server's driver
    /// doesn't say, so its errors are listed: timeouts, lost or refused connections, deadlocks and a database that's
    /// starting, failing over or out of resources. The most severe errors end the connection.
    /// </summary>
    public static bool IsTransient(DbException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception is SqlException sqlServer
            ? sqlServer.Class >= 20 || sqlServer.Number is -2 or -1 or 2 or 53 or 121 or 233 or 1205 or 4060 or 10053 or 10054 or 10060 or 10061
                or 10928 or 10929 or 40197 or 40501 or 40613 or 49918 or 49919 or 49920
            : exception.IsTransient;
    }

    /// <summary>The database's own error code, for logs.</summary>
    public static string? CodeOf(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return (exception as DbException ?? exception.InnerException as DbException) switch
        {
            SqlException sqlServer => sqlServer.Number.ToString(CultureInfo.InvariantCulture),
            var other => other?.SqlState,
        };
    }

    private static Exception? InnerOf(DbUpdateException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.InnerException;
    }
}
