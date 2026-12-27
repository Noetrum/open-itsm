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
    public async Task A_phone_has_a_user_and_recovery_targets_are_on_services_and_applications()
    {
        await SeedAsync();

        async Task<List<string>> KeysAsync(string type) => [.. (await TypeAsync(type)).Fields.Select(f => f.Key)];
        var phone = await KeysAsync(CoreTypes.MobileDevice);
        Assert.Superset(new HashSet<string> { "used_by", "disk_gb", "imei", "serial_number", "lifecycle_stage", "technical_owner" }, phone.ToHashSet());
        Assert.DoesNotContain("cpu_count", phone);
        Assert.Contains("cpu_count", await KeysAsync(CoreTypes.HypervisorHost));
        Assert.Contains("rto_minutes", await KeysAsync(CoreTypes.BusinessService));
        Assert.Contains("rto_minutes", await KeysAsync(CoreTypes.Database));
        Assert.DoesNotContain("serial_number", await KeysAsync(CoreTypes.CloudResource));
        Assert.Contains("expires_on", await KeysAsync(CoreTypes.Certificate));
    }

    [Fact]
    public void No_built_in_type_derives_from_one_an_administrator_may_have_replaced() =>
        Assert.DoesNotContain(CoreTypes.All, t => t.ParentKey is { } parent && CoreTypes.AddedLater.Contains(parent));

    [Fact]
    public async Task A_type_an_administrator_made_before_the_built_in_one_is_left_alone()
    {
        // Even one of another family: before this release nothing stopped it.
        await WithDbAsync(async db =>
        {
            db.Types.Add(new TypeDefinition(Guid.CreateVersion7(), "certificate", "Certificate request", null, "service_request", BaseFamily.WorkItem, isAbstract: false));
            return await db.SaveChangesAsync(Ct);
        });

        await SeedAsync();

        var type = await TypeAsync("certificate");
        Assert.Equal(("Certificate request", false, "service_request"), (type.Name, type.IsCore, type.ParentKey));
        Assert.DoesNotContain(type.Fields, f => f.Key == "expires_on");
        Assert.Contains((await TypeAsync(CoreTypes.MobileDevice)).Fields, f => f.Key == "imei");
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
