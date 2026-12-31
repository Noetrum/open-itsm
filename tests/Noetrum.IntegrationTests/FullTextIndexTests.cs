using Noetrum.Persistence;

namespace Noetrum.IntegrationTests;

/// <summary>Other tests turn off SQL Server's indexing by itself (see <see cref="SearchIndexWait"/>); installations need it.</summary>
public sealed class FullTextIndexTests(EmptyPostgresFixture postgres) : IClassFixture<EmptyPostgresFixture>
{
    [Fact]
    public async Task Migrated_databases_index_text_by_themselves()
    {
        postgres.SkipIfUnavailable();
        Assert.SkipUnless(PostgresFixture.Provider == DatabaseProvider.SqlServer, "Postgres indexes text while saving.");
        postgres.Host.CreateClient().Dispose();

        await using var command = await postgres.CommandAsync(
            "SELECT CONCAT(COUNT(*), ' of ', (SELECT COUNT(*) FROM sys.fulltext_indexes)) FROM sys.fulltext_indexes WHERE is_enabled = 1 AND change_tracking_state_desc = 'AUTO'",
            TestContext.Current.CancellationToken);
        Assert.Equal("4 of 4", await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
    }
}
