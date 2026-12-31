using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Makes searches in tests wait until SQL Server has indexed what was saved before them. It does that in the background,
/// a moment later; Postgres does it while saving.
/// </summary>
internal sealed class SearchIndexWait(string connectionString) : IStartupFilter
{
    /// <summary>Less than the test client waits for an answer, so a test that fails says why.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(90);

    private static readonly TimeSpan UntilResumed = TimeSpan.FromSeconds(15);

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

    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();

        // Status 6 is an error, or a merge put off because many databases index at once. Nothing is running then, so waiting
        // for it to become idle could take half an hour. With no changes pending, what was saved is indexed.
        command.CommandText = """
            SELECT COUNT(*) FROM sys.fulltext_indexes
            WHERE OBJECTPROPERTYEX(object_id, 'TableFulltextPendingChanges') <> 0 OR OBJECTPROPERTYEX(object_id, 'TableFulltextPopulateStatus') NOT IN (0, 6)
            """;
        var started = Stopwatch.GetTimestamp();
        var resumed = started;
        while (await command.ExecuteScalarAsync(cancellationToken) is not 0)
        {
            if (Stopwatch.GetElapsedTime(started) > Longest)
            {
                throw new System.TimeoutException("SQL Server hasn't finished its full-text indexes.");
            }

            if (Stopwatch.GetElapsedTime(resumed) > UntilResumed)
            {
                await ResumeAsync(connection, cancellationToken);
                resumed = Stopwatch.GetTimestamp();
            }

            await Task.Delay(50, cancellationToken);
        }
    }

    /// <summary>
    /// With many databases indexing at once, SQL Server can put one off for half an hour. Reorganizing the catalog is Microsoft's
    /// way to resume it: https://learn.microsoft.com/troubleshoot/sql/database-engine/search/full-text-indexes-populate-slowly.
    /// </summary>
    private static async Task ResumeAsync(Microsoft.Data.SqlClient.SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @sql nvarchar(max) = (SELECT STRING_AGG(CONCAT(N'ALTER FULLTEXT CATALOG ', QUOTENAME(name), N' REORGANIZE;'), N' ') FROM sys.fulltext_catalogs);
            EXEC sp_executesql @sql;
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
