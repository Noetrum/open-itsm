using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.Metadata.Tests;

public sealed class ValueListAdditionsTests : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    public ValueListAdditionsTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(new FakeTimeProvider())
            .AddDbContext<MetadataDbContext>(o => o.UseInMemoryDatabase(database))
            .AddSingleton<TypeRegistry>()
            .AddScoped<IStartupSeed, ValueListAdditions>()
            .BuildServiceProvider();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    private async Task SeedAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IStartupSeed>().SeedAsync(Ct);
    }

    private async Task<List<ValueListItem>> ResolutionCodesAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MetadataDbContext>();
        await db.Database.EnsureCreatedAsync(Ct);
        return (await db.ValueLists.AsNoTracking().Include(l => l.Items).SingleAsync(l => l.Key == CoreTypeFields.Lists.IncidentResolution, Ct))
            .Items.OrderBy(i => i.SortOrder).ToList();
    }

    [Fact]
    public async Task Alert_cleared_is_added_once_after_the_seeded_codes()
    {
        var before = await ResolutionCodesAsync();

        await SeedAsync();
        await SeedAsync();

        var after = await ResolutionCodesAsync();
        var added = Assert.Single(after, i => i.Key == ResolutionCodes.AlertCleared);
        Assert.Equal(before.Count + 1, after.Count);
        Assert.Equal(("Alert cleared", true, before.Max(i => i.SortOrder) + 1), (added.Label, added.IsActive, added.SortOrder));
    }

    [Fact]
    public async Task A_value_an_administrator_already_has_is_left_alone()
    {
        var list = (await ResolutionCodesAsync())[0].ListId;
        await using (var scope = _services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MetadataDbContext>();
            db.Add(new ValueListItem(Guid.NewGuid(), list, ResolutionCodes.AlertCleared, "Monitoring cleared") { IsActive = false, SortOrder = 99 });
            await db.SaveChangesAsync(Ct);
        }

        await SeedAsync();

        var existing = Assert.Single(await ResolutionCodesAsync(), i => i.Key == ResolutionCodes.AlertCleared);
        Assert.Equal(("Monitoring cleared", false), (existing.Label, existing.IsActive));
    }
}
