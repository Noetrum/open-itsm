using DotNet.Testcontainers.Builders;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Provides a fresh, isolated Postgres database for a test class. Uses <c>NOETRUM_TEST_POSTGRES</c>
/// (a connection string whose user may create databases) when set; otherwise starts a Testcontainers
/// PostgreSQL container. When neither is available, tests are skipped rather than failed.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string ServerEnvironmentVariable = "NOETRUM_TEST_POSTGRES";

    private PostgreSqlContainer? _container;
    private string? _adminConnectionString;
    private string? _databaseName;

    public string? ConnectionString { get; private set; }

    public string? UnavailableReason { get; private set; }

    public async ValueTask InitializeAsync()
    {
        _adminConnectionString = Environment.GetEnvironmentVariable(ServerEnvironmentVariable);

        if (string.IsNullOrWhiteSpace(_adminConnectionString))
        {
            try
            {
                _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
                await _container.StartAsync();
                _adminConnectionString = _container.GetConnectionString();
            }
            catch (DockerUnavailableException ex)
            {
                UnavailableReason = $"No Postgres available: set {ServerEnvironmentVariable} or run Docker. ({ex.Message})";
                return;
            }
        }

        _databaseName = $"noetrum_it_{Guid.NewGuid():N}";
        await ExecuteAsync($"CREATE DATABASE {_databaseName}");
        ConnectionString = new NpgsqlConnectionStringBuilder(_adminConnectionString) { Database = _databaseName }.ConnectionString;
    }

    public async ValueTask DisposeAsync()
    {
        if (_databaseName is not null)
        {
            NpgsqlConnection.ClearAllPools();
            await ExecuteAsync($"DROP DATABASE IF EXISTS {_databaseName} WITH (FORCE)");
        }

        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    public void SkipIfUnavailable()
    {
        if (UnavailableReason is not null)
        {
            Assert.Skip(UnavailableReason);
        }
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        // CREATE and DROP DATABASE wait on checkpoints, which can pass the 30 s default while the whole suite runs.
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 180 };
        await command.ExecuteNonQueryAsync();
    }
}
