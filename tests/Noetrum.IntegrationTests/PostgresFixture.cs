using System.Data.Common;
using DotNet.Testcontainers.Builders;
using Microsoft.Data.SqlClient;
using Noetrum.Persistence;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Noetrum.IntegrationTests;

/// <summary>
/// Provides a fresh, isolated database for a test class: on SQL Server when <c>NOETRUM_TEST_SQLSERVER</c> (a connection
/// string whose login may create databases) is set, otherwise on Postgres. For Postgres it uses <c>NOETRUM_TEST_POSTGRES</c>
/// (a connection string whose user may create databases) when set; otherwise starts a Testcontainers
/// PostgreSQL container. When neither is available, tests are skipped rather than failed.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string ServerEnvironmentVariable = "NOETRUM_TEST_POSTGRES";

    public const string SqlServerEnvironmentVariable = "NOETRUM_TEST_SQLSERVER";

    /// <summary>The database server this run tests against.</summary>
    public static DatabaseProvider Provider { get; } =
        string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SqlServerEnvironmentVariable)) ? DatabaseProvider.PostgreSql : DatabaseProvider.SqlServer;

    private PostgreSqlContainer? _container;
    private string? _adminConnectionString;
    private string? _databaseName;

    public string? ConnectionString { get; private set; }

    public string? UnavailableReason { get; private set; }

    public async ValueTask InitializeAsync()
    {
        _databaseName = $"noetrum_it_{Guid.NewGuid():N}";
        if (Provider == DatabaseProvider.SqlServer)
        {
            _adminConnectionString = Environment.GetEnvironmentVariable(SqlServerEnvironmentVariable);

            // Readers see the last committed rows instead of waiting for writers, as on Postgres.
            await ExecuteAsync($"CREATE DATABASE {_databaseName}");
            await ExecuteAsync($"ALTER DATABASE {_databaseName} SET READ_COMMITTED_SNAPSHOT ON");
            ConnectionString = new SqlConnectionStringBuilder(_adminConnectionString) { InitialCatalog = _databaseName }.ConnectionString;
            return;
        }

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
                _databaseName = null;
                return;
            }
        }

        await ExecuteAsync($"CREATE DATABASE {_databaseName}");
        ConnectionString = new NpgsqlConnectionStringBuilder(_adminConnectionString) { Database = _databaseName }.ConnectionString;
    }

    public async ValueTask DisposeAsync()
    {
        if (_databaseName is not null)
        {
            if (Provider == DatabaseProvider.SqlServer)
            {
                SqlConnection.ClearAllPools();
                await ExecuteAsync($"ALTER DATABASE {_databaseName} SET SINGLE_USER WITH ROLLBACK IMMEDIATE");
                await ExecuteAsync($"DROP DATABASE {_databaseName}");
                return;
            }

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

    /// <summary>Opens a connection to the test database and prepares a command on it, for tests that look past the API.</summary>
    public async Task<DbCommand> CommandAsync(string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        var connection = new DatabaseOptions { Provider = Provider, ConnectionString = ConnectionString! }.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            (parameter.ParameterName, parameter.Value) = (name, value);
            command.Parameters.Add(parameter);
        }

        // The connection goes with the command, so callers have one thing to dispose of.
        command.Disposed += (_, _) => connection.Dispose();
        return command;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new DatabaseOptions { Provider = Provider, ConnectionString = _adminConnectionString! }.CreateConnection();
        await connection.OpenAsync();
        // CREATE and DROP DATABASE wait on checkpoints, which can pass the 30 s default while the whole suite runs.
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 180;
        await command.ExecuteNonQueryAsync();
    }
}
