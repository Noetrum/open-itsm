using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Rules;
using Noetrum.Modules.Metadata.Validation;
using Noetrum.Persistence;

namespace Noetrum.Modules.Metadata.Tests;

public sealed class BuiltInCiFieldsTests : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    public BuiltInCiFieldsTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero)))
            .AddDbContext<MetadataDbContext>(o => o.UseInMemoryDatabase(database))
            .AddSingleton(JsonLogicEvaluator.CreateDefault())
            .AddSingleton<RecordValidator>()
            .AddSingleton<RuleEngine>()
            .AddSingleton<TypeRegistry>()
            .AddScoped<MetadataService>()
            .AddScoped<IStartupSeed, BuiltInCiFields>()
            .BuildServiceProvider();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    private async Task SeedAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IStartupSeed>().SeedAsync(Ct);
    }

    private async Task<T> WithDbAsync<T>(Func<MetadataDbContext, Task<T>> read)
    {
        await using var scope = _services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<MetadataDbContext>());
    }

    private async Task<ResolvedTypeDto> TypeAsync(string key)
    {
        await using var scope = _services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<MetadataService>().GetTypeAsync(key, Ct))!;
    }

    [Fact]
    public async Task Adds_every_list_and_field_once()
    {
        await SeedAsync();
        await SeedAsync();

        var lists = await WithDbAsync(db => db.ValueLists.AsNoTracking().Include(l => l.Items).ToListAsync(Ct));
        foreach (var builtIn in BuiltInCiFields.Lists)
        {
            var list = Assert.Single(lists, l => l.Key == builtIn.Key);
            Assert.Equal(builtIn.Values.Select(v => v.Key), list.Items.OrderBy(i => i.SortOrder).Select(i => i.Key));
        }

        var fields = await WithDbAsync(db => db.Fields.AsNoTracking().ToListAsync(Ct));
        Assert.Equal(BuiltInCiFields.Fields.Length, fields.Count);
    }

    [Fact]
    public async Task Servers_inherit_hardware_and_common_fields_and_applications_do_not()
    {
        await SeedAsync();

        var server = (await TypeAsync(CoreTypes.Server)).Fields.Select(f => f.Key).ToList();
        var application = (await TypeAsync(CoreTypes.Application)).Fields.Select(f => f.Key).ToList();

        Assert.Contains("environment", server);
        Assert.Contains("serial_number", server);
        Assert.Contains("operating_system", server);
        Assert.Contains("cpu_count", server);
        Assert.Contains("environment", application);
        Assert.DoesNotContain("serial_number", application);
        Assert.Contains("version", (await TypeAsync(CoreTypes.Database)).Fields.Select(f => f.Key));
    }

    [Fact]
    public async Task Fields_an_administrator_already_has_are_left_alone()
    {
        await using (var scope = _services.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<MetadataService>();
            // The same key on the same type: adopted as is.
            Assert.True((await service.AddFieldAsync(CoreTypes.Hardware, new AddFieldRequest("serial_number", "Serial", FieldType.Text, MaxLength: 30), Ct)).IsSuccess);
            // A key built-in fields use, taken lower in the hierarchy: the built-in one is skipped.
            Assert.True((await service.CreateTypeAsync(new CreateTypeRequest("laptop", "Laptop", CoreTypes.Computer), Ct)).IsSuccess);
            Assert.True((await service.AddFieldAsync("laptop", new AddFieldRequest("model", "Laptop model", FieldType.Text), Ct)).IsSuccess);
        }

        await SeedAsync();

        var hardware = (await TypeAsync(CoreTypes.Hardware)).Fields;
        Assert.Equal(("Serial", 30), hardware.Where(f => f.Key == "serial_number").Select(f => (f.Label, f.MaxLength ?? 0)).Single());
        Assert.DoesNotContain(hardware, f => f.Key == "model");
        Assert.Contains(hardware, f => f.Key == "manufacturer");
        Assert.Equal("laptop", (await TypeAsync("laptop")).Fields.Single(f => f.Key == "model").DeclaredOn);
    }
}
