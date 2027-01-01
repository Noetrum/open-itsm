using System.Net;
using System.Net.Http.Json;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Suppliers, and the contracts and orders with them.</summary>
public sealed class AgreementTests : IClassFixture<PostgresFixture>, IDisposable
{
    private const string Agreements = "/api/v1/cmdb/agreements";
    private const string Suppliers = "/api/v1/cmdb/suppliers";
    private readonly PostgresFixture _postgres;
    private readonly HttpClient? _http;

    public AgreementTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        _http = postgres.ConnectionString is null ? null : postgres.Host.CreateClient();
    }

    public void Dispose() => _http?.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Manager => new(_http!, "contract-manager", "itsm-cmdb-managers");

    private static string Unique(string name) => $"{name} {Guid.NewGuid():N}";

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiClient.Json, Ct))!;
    }

    private async Task<SupplierDto> SupplierAsync(string name) => await ReadAsync<SupplierDto>(await Manager.PostAsync(Suppliers, new { name }));

    [Fact]
    public async Task A_contract_says_when_to_give_notice_and_shows_on_its_items()
    {
        _postgres.SkipIfUnavailable();
        var supplier = await SupplierAsync(Unique("Contoso"));
        var item = await ReadAsync<ConfigurationItemDto>(await Manager.PostAsync("/api/v1/cmdb/items", new { typeKey = "server", name = Unique("srv") }));
        var request = new
        {
            kind = "Contract",
            name = Unique("Support"),
            supplierId = supplier.Id,
            startsOn = "2027-01-01",
            endsOn = "2027-12-31",
            noticeDays = 30,
            amount = new { value = 1200.50m, currency = "EUR", per = "Year" },
            items = new[] { item.Id },
        };

        var created = await ReadAsync<AgreementDto>(await Manager.PostAsync(Agreements, request));

        Assert.Equal(new DateOnly(2027, 12, 1), created.NoticeBy);
        Assert.Equal(new AgreementAmount(1200.50m, "EUR", AmountPeriod.Year), created.Amount);
        Assert.Equal(created.Id, Assert.Single(await Manager.GetJsonAsync<List<AgreementSummary>>($"/api/v1/cmdb/items/{item.Id}/agreements")).Id);

        // Found by its supplier's name too, and gone from the item once it's taken off.
        Assert.Equal(created.Id, Assert.Single((await Manager.GetJsonAsync<AgreementList>($"{Agreements}?kind=Contract&q={Uri.EscapeDataString(supplier.Name)}")).Items).Id);
        Assert.Empty((await Manager.GetJsonAsync<AgreementList>($"{Agreements}?kind=Order&q={Uri.EscapeDataString(supplier.Name)}")).Items);
        var update = new { kind = "Contract", name = "Ended", supplierId = supplier.Id, status = "Done", endsOn = "2027-12-31", noticeDays = 30 };
        var updated = await ReadAsync<AgreementDto>(await Manager.SendIfMatchAsync(HttpMethod.Put, $"{Agreements}/{created.Id}", update, created.Version));
        Assert.Null(updated.NoticeBy);
        Assert.Empty(await Manager.GetJsonAsync<List<AgreementSummary>>($"/api/v1/cmdb/items/{item.Id}/agreements"));
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Agreements}/{created.Id}", null, created.Version)).StatusCode);
    }

    [Fact]
    public async Task A_supplier_stays_while_something_was_agreed_with_it()
    {
        _postgres.SkipIfUnavailable();
        var supplier = await SupplierAsync(Unique("Fabrikam"));
        var order = await ReadAsync<AgreementDto>(await Manager.PostAsync(Agreements, new { kind = "Order", name = "Switches", supplierId = supplier.Id }));
        Assert.Equal(1, Assert.Single(await Manager.GetJsonAsync<List<SupplierDto>>(Suppliers), s => s.Id == supplier.Id).Agreements);

        Assert.Equal(HttpStatusCode.Conflict, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Suppliers}/{supplier.Id}", null, supplier.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Agreements}/{order.Id}", null, order.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Manager.SendIfMatchAsync(HttpMethod.Delete, $"{Suppliers}/{supplier.Id}", null, supplier.Version)).StatusCode);
    }

    [Fact]
    public async Task Mistakes_are_named_by_field()
    {
        _postgres.SkipIfUnavailable();
        var supplier = await SupplierAsync(Unique("Same"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Manager.PostAsync(Suppliers, new { name = supplier.Name })).StatusCode);

        var response = await Manager.PostAsync(Agreements, new
        {
            kind = "Order",
            name = "",
            supplierId = Guid.NewGuid(),
            startsOn = "2027-02-01",
            endsOn = "2027-01-01",
            noticeDays = 5,
            amount = new { value = 1.005m, currency = "eur" },
            items = new[] { Guid.NewGuid() },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.All(["\"name\"", "supplierId", "endsOn", "noticeDays", "amount.value", "amount.currency", "\"items\""], field => Assert.Contains(field, body, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Amounts_are_only_for_people_who_may_see_them()
    {
        _postgres.SkipIfUnavailable();
        var agent = new ApiClient(_http!, "contract-agent", "itsm-agents");
        var desk = new ApiClient(_http!, "contract-desk", "itsm-desk-managers");
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync(Agreements)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync($"/api/v1/cmdb/items/{Guid.NewGuid()}/agreements")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await desk.GetAsync(Agreements)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsync(Suppliers, new { name = "x" })).StatusCode);
    }
}
