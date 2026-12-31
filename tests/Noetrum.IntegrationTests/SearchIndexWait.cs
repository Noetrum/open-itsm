using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Makes searches in tests find what was saved before them. SQL Server indexes text in the background; Postgres does it while saving.
/// Test databases don't index by themselves (see <see cref="IndexOnlyWhenAskedAsync"/>), so this starts it before a search.
/// </summary>
internal sealed class SearchIndexWait(string connectionString) : IStartupFilter
{
    /// <summary>Less than the test client waits for an answer, so a test that fails says why.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(90);

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, proceed) =>
        {
            // Previews of actions on many records take their search in the body.
            if (context.Request.Query.ContainsKey("q") || context.Request.Path.Value?.Contains("preview", StringComparison.OrdinalIgnoreCase) == true)
            {
                await WaitAsync(context.RequestAborted);
            }

            await proceed(context);
        });
        next(app);
    };

    /// <summary>
    /// Turns off indexing by itself. With dozens of databases doing that at once, SQL Server puts some off for up to half an hour:
    /// https://learn.microsoft.com/troubleshoot/sql/database-engine/search/full-text-indexes-populate-slowly.
    /// </summary>
    public async Task IndexOnlyWhenAskedAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @sql nvarchar(max) = (SELECT STRING_AGG(CONCAT(N'ALTER FULLTEXT INDEX ON ', QUOTENAME(OBJECT_SCHEMA_NAME(object_id)), N'.', QUOTENAME(OBJECT_NAME(object_id)),
                N' SET CHANGE_TRACKING MANUAL;'), N' ') FROM sys.fulltext_indexes);
            EXEC sp_executesql @sql;
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();

        // Status 0 is idle, and 6 an error or a merge that was put off: nothing is running then.
        command.CommandText = """
            DECLARE @busy int, @sql nvarchar(max);
            SELECT @busy = COUNT(*), @sql = STRING_AGG(CASE WHEN status IN (0, 6) THEN CONCAT(N'ALTER FULLTEXT INDEX ON ', name, N' START UPDATE POPULATION;') END, N' ')
            FROM (SELECT CONCAT(QUOTENAME(OBJECT_SCHEMA_NAME(object_id)), N'.', QUOTENAME(OBJECT_NAME(object_id))) AS name,
                    CAST(OBJECTPROPERTYEX(object_id, 'TableFulltextPendingChanges') AS int) AS pending,
                    CAST(OBJECTPROPERTYEX(object_id, 'TableFulltextPopulateStatus') AS int) AS status
                FROM sys.fulltext_indexes) AS indexes
            WHERE pending <> 0 OR status NOT IN (0, 6);
            IF @sql IS NOT NULL EXEC sp_executesql @sql;
            SELECT @busy;
            """;
        var started = Stopwatch.GetTimestamp();
        while (await command.ExecuteScalarAsync(cancellationToken) is not 0)
        {
            if (Stopwatch.GetElapsedTime(started) > Longest)
            {
                throw new System.TimeoutException("SQL Server hasn't finished its full-text indexes.");
            }

            await Task.Delay(50, cancellationToken);
        }
    }
}
