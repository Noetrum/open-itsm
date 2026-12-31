using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Persistence;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

internal static class IntegrationFactory
{
    /// <summary>Subject of a bootstrap System Administrator, for setup steps such as creating groups.</summary>
    public const string RootSubject = "root";

    /// <summary>The real host on the fixture's database, migrated on startup, syncing group claims on every request.</summary>
    public static NoetrumFactory Create(string connectionString)
    {
        var factory = new NoetrumFactory()
            .WithDatabase(connectionString, PostgresFixture.Provider)
            .WithSetting("Security:BootstrapAdmins:0", RootSubject)
            .WithSetting("People:ClaimSyncInterval", "00:00:00");
        return PostgresFixture.Provider == DatabaseProvider.SqlServer
            ? factory.WithServices(services => services.AddSingleton<IStartupFilter>(new SearchIndexWait(connectionString)))
            : factory;
    }
}
