using DotNet.Testcontainers.Builders;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Noetrum.IntegrationTests.PostgresServer))]

namespace Noetrum.IntegrationTests;

/// <summary>
/// The Postgres server for the whole run. Uses <c>NOETRUM_TEST_POSTGRES</c> (a connection string whose user may
/// create databases) when set; otherwise starts a Testcontainers PostgreSQL container.
/// </summary>
public sealed class PostgresServer : IAsyncLifetime
{
    public const string ServerEnvironmentVariable = "NOETRUM_TEST_POSTGRES";

    private readonly SemaphoreSlim _templateLock = new(1, 1);
    private PostgreSqlContainer? _container;
    private string? _adminConnectionString;
    private string? _template;

    public string? UnavailableReason { get; private set; }

    public async ValueTask InitializeAsync()
    {
        _adminConnectionString = Environment.GetEnvironmentVariable(ServerEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(_adminConnectionString))
        {
            return;
        }

        try
        {
            _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
            await _container.StartAsync();
            _adminConnectionString = _container.GetConnectionString();
        }
        catch (DockerUnavailableException ex)
        {
            UnavailableReason = $"No Postgres available: set {ServerEnvironmentVariable} or run Docker. ({ex.Message})";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_template is not null)
        {
            await DropDatabaseAsync(_template);
        }

        if (_container is not null)
        {
            await _container.DisposeAsync();
        }

        _templateLock.Dispose();
    }

    /// <summary>Creates a database: empty, or a copy of one the host has migrated and seeded, which is much faster than doing that again.</summary>
    /// <returns>Its name.</returns>
    internal async Task<string> CreateDatabaseAsync(bool isEmpty)
    {
        var name = $"noetrum_it_{Guid.NewGuid():N}";
        await ExecuteAsync(isEmpty ? $"CREATE DATABASE {name}" : $"CREATE DATABASE {name} TEMPLATE {await TemplateAsync()}");
        return name;
    }

    internal Task DropDatabaseAsync(string name) => ExecuteAsync($"DROP DATABASE IF EXISTS {name} WITH (FORCE)");

    internal string ConnectionStringFor(string database) => new NpgsqlConnectionStringBuilder(_adminConnectionString) { Database = database }.ConnectionString;

    private async Task<string> TemplateAsync()
    {
        await _templateLock.WaitAsync();
        try
        {
            if (_template is null)
            {
                var name = await CreateDatabaseAsync(isEmpty: true);
                var connectionString = ConnectionStringFor(name);
                await using (var factory = IntegrationFactory.Create(connectionString))
                {
                    factory.CreateClient().Dispose();
                }

                // Postgres only copies a database that nobody is connected to.
                NpgsqlConnection.ClearAllPools();
                _template = name;
            }

            return _template;
        }
        finally
        {
            _templateLock.Release();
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
