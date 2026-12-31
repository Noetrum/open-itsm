using System.Data.Common;
using Noetrum.Persistence;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// A database for one test class, already migrated and seeded, on the <see cref="PostgresServer"/>. Without a server, tests are skipped rather than failed.
/// </summary>
public class PostgresFixture(PostgresServer server) : IAsyncLifetime
{
    /// <summary>The kind of database this run tests against.</summary>
    public static DatabaseProvider Provider => PostgresServer.Provider;

    private readonly Lock _hostLock = new();
    private string? _databaseName;
    private NoetrumFactory? _host;

    public string? ConnectionString { get; private set; }

    public string? UnavailableReason => server.UnavailableReason;

    /// <summary>
    /// The host with the usual settings, shared by the tests of the class since starting one takes longer than most tests. Don't dispose it.
    /// Tests that need services or a clock of their own use <see cref="IntegrationFactory"/>.
    /// </summary>
    public NoetrumFactory Host => HostWith(factory => factory);

    /// <summary>Like <see cref="Host"/>, with other settings. A class has one shared host, so only its first call configures it.</summary>
    public NoetrumFactory HostWith(Func<NoetrumFactory, NoetrumFactory> configure)
    {
        lock (_hostLock)
        {
            return _host ??= configure(IntegrationFactory.Create(ConnectionString ?? throw new InvalidOperationException("There's no database.")));
        }
    }

    protected virtual bool IsEmpty => false;

    public async ValueTask InitializeAsync()
    {
        if (UnavailableReason is null)
        {
            _databaseName = await server.CreateDatabaseAsync(IsEmpty);
            ConnectionString = server.ConnectionStringFor(_databaseName);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }

        if (_databaseName is not null)
        {
            await server.DropDatabaseAsync(_databaseName);
        }

        GC.SuppressFinalize(this);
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
}

/// <summary>A database without any schema, for tests of migrating and seeding it.</summary>
public sealed class EmptyPostgresFixture(PostgresServer server) : PostgresFixture(server)
{
    protected override bool IsEmpty => true;
}
