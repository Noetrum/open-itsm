using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Startup seeds when migrations are applied by a deploy step rather than at startup.</summary>
public sealed class StartupSeedTests(EmptyPostgresFixture postgres) : IClassFixture<EmptyPostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<bool> HasAlertClearedAsync(NoetrumFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MetadataDbContext>();
        return await db.ValueLists.AsNoTracking()
            .Where(l => l.Key == CoreTypeFields.Lists.IncidentResolution)
            .SelectMany(l => l.Items)
            .AnyAsync(i => i.Key == ResolutionCodes.AlertCleared, Ct);
    }

    [Fact]
    public async Task Seeds_run_after_a_deploy_step_migrated_only_when_asked()
    {
        postgres.SkipIfUnavailable();

        // The "deploy step": migrations only.
        using (var migrate = IntegrationFactory.Create(postgres.ConnectionString!).WithSetting("Database:RunStartupSeeds", "false"))
        {
            migrate.CreateClient().Dispose();
            Assert.False(await HasAlertClearedAsync(migrate));
        }

        // The app, not migrating: without the setting it leaves seeds alone and warns.
        using (var app = IntegrationFactory.Create(postgres.ConnectionString!).WithSetting("Database:ApplyMigrationsOnStartup", "false"))
        {
            app.CreateClient().Dispose();
            Assert.False(await HasAlertClearedAsync(app));
        }

        // With it, and nothing pending, the seeds run.
        using var seeded = IntegrationFactory.Create(postgres.ConnectionString!)
            .WithSetting("Database:ApplyMigrationsOnStartup", "false")
            .WithSetting("Database:RunStartupSeeds", "true");
        seeded.CreateClient().Dispose();
        Assert.True(await HasAlertClearedAsync(seeded));
    }
}
