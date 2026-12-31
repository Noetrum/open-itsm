using DotNet.Testcontainers.Builders;
using Microsoft.Data.SqlClient;
using Noetrum.Persistence;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Noetrum.IntegrationTests.PostgresServer))]

namespace Noetrum.IntegrationTests;

/// <summary>
/// The database server for the whole run: SQL Server when <c>NOETRUM_TEST_SQLSERVER</c> (a connection string whose login may
/// create, back up and restore databases) is set, otherwise Postgres. For Postgres it uses <c>NOETRUM_TEST_POSTGRES</c> (a connection string whose user may
/// create databases) when set; otherwise starts a Testcontainers PostgreSQL container.
/// </summary>
public sealed class PostgresServer : IAsyncLifetime
{
    public const string ServerEnvironmentVariable = "NOETRUM_TEST_POSTGRES";

    public const string SqlServerEnvironmentVariable = "NOETRUM_TEST_SQLSERVER";

    public static DatabaseProvider Provider { get; } =
        string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SqlServerEnvironmentVariable)) ? DatabaseProvider.PostgreSql : DatabaseProvider.SqlServer;

    private readonly SemaphoreSlim _templateLock = new(1, 1);
    private PostgreSqlContainer? _container;
    private string? _adminConnectionString;
    private string? _template;

    public string? UnavailableReason { get; private set; }

    public async ValueTask InitializeAsync()
    {
        _adminConnectionString = Environment.GetEnvironmentVariable(Provider == DatabaseProvider.SqlServer ? SqlServerEnvironmentVariable : ServerEnvironmentVariable);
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
            if (Provider == DatabaseProvider.SqlServer)
            {
                await ExecuteAsync($"DECLARE @file nvarchar(4000) = {BackupFile(_template)}; EXEC master.sys.xp_delete_files @file");
            }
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
        if (Provider == DatabaseProvider.SqlServer)
        {
            await CreateSqlServerDatabaseAsync(name, isEmpty);
            return name;
        }

        await ExecuteAsync(isEmpty ? $"CREATE DATABASE {name}" : $"CREATE DATABASE {name} TEMPLATE {await TemplateAsync()}");
        return name;
    }

    internal Task DropDatabaseAsync(string name) => ExecuteAsync(Provider == DatabaseProvider.SqlServer
        ? $"ALTER DATABASE {name} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {name}"
        : $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");

    internal string ConnectionStringFor(string database) => Provider == DatabaseProvider.SqlServer
        ? new SqlConnectionStringBuilder(_adminConnectionString) { InitialCatalog = database }.ConnectionString
        : new NpgsqlConnectionStringBuilder(_adminConnectionString) { Database = database }.ConnectionString;

    private static string BackupFile(string database) => $"CONCAT(CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(3000)), N'{database}.bak')";

    private async Task CreateSqlServerDatabaseAsync(string name, bool isEmpty)
    {
        if (isEmpty)
        {
            // Readers see the last committed rows instead of waiting for writers, as on Postgres.
            await ExecuteAsync($"CREATE DATABASE {name}");
            await ExecuteAsync($"ALTER DATABASE {name} SET READ_COMMITTED_SNAPSHOT ON");
            return;
        }

        // SQL Server has no templates, so the copy is a restored backup, with files of its own.
        var template = await TemplateAsync();
        await ExecuteAsync(
            $"""
            DECLARE @file nvarchar(4000) = {BackupFile(template)}, @path nvarchar(3000) = CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(3000)), @sql nvarchar(max);
            SELECT @sql = CONCAT(N'RESTORE DATABASE {name} FROM DISK = @file WITH ',
                STRING_AGG(CONCAT(N'MOVE N''', name, N''' TO N''', @path, N'{name}_', file_id, N''''), N', '))
            FROM sys.master_files WHERE database_id = DB_ID(N'{template}');
            EXEC sp_executesql @sql, N'@file nvarchar(4000)', @file;
            """);
    }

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

                if (Provider == DatabaseProvider.SqlServer)
                {
                    // Otherwise every copy would index the same rows again, and searches would wait for that.
                    var index = new SearchIndexWait(connectionString);
                    await index.WaitAsync(CancellationToken.None);
                    await index.IndexOnlyWhenAskedAsync(CancellationToken.None);
                    await ExecuteAsync($"DECLARE @file nvarchar(4000) = {BackupFile(name)}; BACKUP DATABASE {name} TO DISK = @file WITH INIT, COMPRESSION");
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
        await using var connection = new DatabaseOptions { Provider = Provider, ConnectionString = _adminConnectionString! }.CreateConnection();
        await connection.OpenAsync();
        // CREATE and DROP DATABASE wait on checkpoints, which can pass the 30 s default while the whole suite runs.
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 180;
        await command.ExecuteNonQueryAsync();
    }
}
