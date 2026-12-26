using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class ApprovalPolicyUpgradesTests : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    public ApprovalPolicyUpgradesTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddLogging()
            .AddDbContext<ServiceDeskDbContext>(o => o.UseInMemoryDatabase(database))
            .AddScoped<IStartupSeed, ApprovalPolicyUpgrades>()
            .BuildServiceProvider();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    private async Task<ApprovalPolicy> NormalAsync(Action<ApprovalPolicy>? edit = null)
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>();
        await db.Database.EnsureCreatedAsync(Ct);
        var policy = await db.ApprovalPolicies.SingleAsync(p => p.Id == ApprovalPolicyUpgrades.NormalChangeId, Ct);
        if (edit is not null)
        {
            edit(policy);
            await db.SaveChangesAsync(Ct);
        }

        return policy;
    }

    private async Task UpgradeAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IStartupSeed>().SeedAsync(Ct);
    }

    [Fact]
    public async Task The_unedited_seeded_policy_moves_to_approver_groups_without_a_new_revision()
    {
        Assert.Equal(ApprovalPolicyUpgrades.OriginalNormalStages, (await NormalAsync()).Stages);

        await UpgradeAsync();
        await UpgradeAsync();

        var upgraded = await NormalAsync();
        Assert.Equal(ApprovalPolicyUpgrades.CurrentNormalStages, upgraded.Stages);
        Assert.Equal(1, upgraded.Revision);
    }

    [Fact]
    public async Task A_policy_an_administrator_edited_is_left_alone()
    {
        await NormalAsync(p => p.Touch(DateTimeOffset.UnixEpoch));

        await UpgradeAsync();

        Assert.Equal(ApprovalPolicyUpgrades.OriginalNormalStages, (await NormalAsync()).Stages);
    }
}
