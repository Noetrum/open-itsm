using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>
/// A database for one test class, already migrated and seeded. Without a Postgres server, tests are skipped rather than failed.
/// </summary>
public class PostgresFixture(PostgresServer server) : IAsyncLifetime
{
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
}

/// <summary>A database without any schema, for tests of migrating and seeding it.</summary>
public sealed class EmptyPostgresFixture(PostgresServer server) : PostgresFixture(server)
{
    protected override bool IsEmpty => true;
}
