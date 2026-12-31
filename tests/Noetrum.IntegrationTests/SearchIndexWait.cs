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
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(60);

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

    private async Task WaitAsync(CancellationToken cancellationToken)
    {
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM sys.fulltext_indexes
            WHERE OBJECTPROPERTYEX(object_id, 'TableFulltextPendingChanges') <> 0 OR OBJECTPROPERTYEX(object_id, 'TableFulltextPopulateStatus') <> 0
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
