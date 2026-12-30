using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Client;
using Noetrum.Connectors.Agent;
using Noetrum.Connectors.Devices;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Integrations;
using Noetrum.Testing;
using AgentOptions = Noetrum.Connectors.Agent.AgentOptions;

namespace Noetrum.IntegrationTests;

/// <summary>The device agent against the real API, with a stand-in for the computer it runs on.</summary>
public sealed class DeviceAgentTests : IClassFixture<PostgresFixture>, IDisposable
{
    private static readonly string[] FleetPermissions = ["agents.enrol", "cmdb.discover"];
    private static readonly string[] EnrolOnly = ["agents.enrol"];
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("agent-");
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

    public DeviceAgentTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString).WithServices(services => services.AddSingleton<TimeProvider>(_time));
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
        _directory.Delete(recursive: true);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiClient Root => new(_http!, IntegrationFactory.RootSubject);

    private async Task<(string ClientId, string EnrolmentKey)> FleetAsync()
    {
        var clientId = $"fleet-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(Root, clientId, FleetPermissions);
        Assert.Equal(HttpStatusCode.Created, (await Root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        var response = await Root.PostAsync($"/api/v1/integrations/clients/{clientId}/api-keys", new { name = "Enrolment", expiresAt = _time.GetUtcNow().AddDays(300), permissions = EnrolOnly });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (clientId, (await response.Content.ReadFromJsonAsync<CreatedApiKeyDto>(ApiClient.Json, Ct))!.Key);
    }

    private async Task<IReadOnlyList<EnrolledAgentDto>> AgentsAsync(string clientId) =>
        (await Root.GetJsonAsync<EnrolledAgentPage>($"/api/v1/integrations/clients/{clientId}/agents")).Items;

    private Computer Start(string serial) => new(_factory!, _time, Path.Combine(_directory.FullName, Guid.NewGuid().ToString("N")), serial);

    [Fact]
    public async Task A_computer_enrols_reports_itself_and_keeps_its_key_fresh()
    {
        _postgres.SkipIfUnavailable();
        var (clientId, enrolmentKey) = await FleetAsync();
        using var computer = Start("AGENT-0001");
        Assert.False(await computer.RunAsync());

        await computer.ConfigureAsync(enrolmentKey);
        Assert.True(await computer.RunAsync(dryRun: true));
        Assert.Empty(await AgentsAsync(clientId));

        Assert.True(await computer.RunAsync());
        Assert.Null(await computer.Store.LoadEnrolmentKeyAsync(Ct));
        var agent = Assert.Single(await AgentsAsync(clientId));
        Assert.Equal((AgentStatus.Active, "serial:AGENT-0001", "pc-AGENT-0001"), (agent.Status, agent.ExternalId, agent.Name));

        // A serial number that can't be read today doesn't make it another device.
        computer.Finding = computer.Finding with { SerialNumber = null, OsVersion = "26.04" };
        Assert.True(await computer.RunAsync());
        var item = Assert.Single((await Root.GetJsonAsync<ItemPage>("/api/v1/cmdb/items?limit=50")).Items, i => i.Name == "pc-AGENT-0001");
        var saved = await Root.GetJsonAsync<ConfigurationItemDto>($"/api/v1/cmdb/items/{item.Id}");
        Assert.Equal(("computer", "AGENT-0001", "26.04", clientId), (saved.TypeKey, saved.Ext["serial_number"]?.ToString(), saved.Ext["os_version"]?.ToString(), saved.ExternalSource));

        // Over a year, on keys that last 90 days.
        for (var i = 0; i < 10; i++)
        {
            _time.Advance(TimeSpan.FromDays(40));
            Assert.True(await computer.RunAsync());
        }

        Assert.Single(await AgentsAsync(clientId));
    }

    [Fact]
    public async Task Answers_that_got_lost_do_not_lock_a_computer_out()
    {
        _postgres.SkipIfUnavailable();
        var (_, enrolmentKey) = await FleetAsync();
        using var computer = Start("AGENT-0002");
        await computer.ConfigureAsync(enrolmentKey);

        // Enrolled, but the computer never heard.
        await computer.Clients.For(enrolmentKey).Api.V1.Discovery.Agents.PostAsync(new() { ExternalId = "serial:AGENT-0002", Name = "pc1" }, cancellationToken: Ct);
        Assert.True(await computer.RunAsync());

        // Renewed, and the new key used, but the computer went down before it could note that.
        _time.Advance(TimeSpan.FromDays(50));
        Assert.True(await computer.RunAsync());
        var before = (await computer.Store.LoadAsync(Ct))!;
        Assert.NotNull(before.NextKey);
        Assert.True(await computer.RunAsync());
        await computer.Store.SaveAsync(before, Ct);
        Assert.True(await computer.RunAsync());

        // Renewed twice, with only the first answer kept: the current key still works.
        _time.Advance(TimeSpan.FromDays(50));
        Assert.True(await computer.RunAsync());
        await computer.Clients.For((await computer.Store.LoadAsync(Ct))!.Key.Value).Api.V1.Discovery.Agents.Renew.PostAsync(cancellationToken: Ct);
        Assert.True(await computer.RunAsync());
        Assert.True(await computer.RunAsync());
    }

    [Fact]
    public async Task Reinstalled_computers_wait_for_release_and_clones_enrol_as_themselves()
    {
        _postgres.SkipIfUnavailable();
        var (clientId, enrolmentKey) = await FleetAsync();
        using var computer = Start("AGENT-0003");
        await computer.ConfigureAsync(enrolmentKey);
        Assert.True(await computer.RunAsync());

        using var reinstalled = Start("AGENT-0003");
        await reinstalled.ConfigureAsync(enrolmentKey);
        Assert.False(await reinstalled.RunAsync());
        Assert.NotNull(await reinstalled.Store.LoadEnrolmentKeyAsync(Ct));
        Assert.Equal(HttpStatusCode.NoContent, (await Root.DeleteAsync($"/api/v1/integrations/clients/{clientId}/agents/{Assert.Single(await AgentsAsync(clientId)).Id}")).StatusCode);
        Assert.True(await reinstalled.RunAsync());

        // The same disk in another computer.
        reinstalled.Finding = reinstalled.Finding with { SerialNumber = "AGENT-0004", HostName = "pc4" };
        Assert.False(await reinstalled.RunAsync());
        await reinstalled.ConfigureAsync(enrolmentKey);
        Assert.True(await reinstalled.RunAsync());
        Assert.Equal(["serial:AGENT-0003", "serial:AGENT-0004"], (await AgentsAsync(clientId)).Select(a => a.ExternalId).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_computer_reports_its_software_and_is_reported_without_it_when_that_fails()
    {
        _postgres.SkipIfUnavailable();
        var (_, enrolmentKey) = await FleetAsync();
        using var computer = Start("AGENT-0005");
        await computer.ConfigureAsync(enrolmentKey);
        computer.Software = [new SoftwareEntry("7-Zip", "24.09", "Igor Pavlov"), new SoftwareEntry("Unversioned", null, null)];
        Assert.True(await computer.RunAsync());
        var id = Assert.Single((await Root.GetJsonAsync<ItemPage>("/api/v1/cmdb/items?limit=50")).Items, i => i.Name == "pc-AGENT-0005").Id;
        await HasBothAsync();

        computer.Software = [];
        Assert.True(await computer.RunAsync());
        computer.Software = null;
        Assert.True(await computer.RunAsync());
        await HasBothAsync();

        async Task HasBothAsync() => Assert.Equal(
            [("7-Zip", "24.09", "Igor Pavlov"), ("Unversioned", null, null)],
            (await Root.GetJsonAsync<ItemSoftwareDto>($"/api/v1/cmdb/items/{id}/software")).Items.Select(s => (s.Name, s.Version, s.Publisher)));
    }

    private sealed record ItemPage(IReadOnlyList<ItemRow> Items);

    private sealed record ItemRow(Guid Id, string Name);

    private sealed class Computer : ILocalDevice, IDisposable
    {
        private readonly TimeProvider _time;
        private readonly Uri _server;
        private readonly HttpClient _http;

        public Computer(NoetrumFactory factory, TimeProvider time, string directory, string serial)
        {
            _time = time;
            _server = factory.ClientOptions.BaseAddress;
            Store = new StateStore(new StateDirectory(directory));
            Finding = new Finding { Kind = DeviceKind.Computer, SerialNumber = serial, HostName = $"pc-{serial}", OperatingSystem = "Ubuntu", OsVersion = "24.04", MemoryGb = 16 };
            _http = factory.CreateDefaultClient([.. NoetrumClientFactory.CreateHandlers(ClientOptions(string.Empty))]);
            Clients = new NoetrumClients(key => NoetrumClientFactory.Create(ClientOptions(key), _http));
        }

        public Finding Finding { get; set; }

        public StateStore Store { get; }

        public NoetrumClients Clients { get; }

        public Task ConfigureAsync(string enrolmentKey) => Store.ConfigureAsync(_server, enrolmentKey, Ct);

        public Task<bool> RunAsync(bool dryRun = false) => new AgentRun(
            this, Store, Clients, Options.Create(new ServerOptions { Url = _server }), Options.Create(new AgentOptions { DryRun = dryRun }), Options.Create(new TypeOptions()),
            _time, NullLogger<AgentRun>.Instance).RunAsync(Ct);

        Task<(Finding Finding, string? Address)> ILocalDevice.ReadAsync(string? macBefore, CancellationToken cancellationToken) =>
            Task.FromResult<(Finding, string?)>((Finding, "10.0.0.5"));

        public IReadOnlyList<SoftwareEntry>? Software { get; set; }

        Task<IReadOnlyList<SoftwareEntry>?> ILocalDevice.ReadSoftwareAsync(CancellationToken cancellationToken) =>
            Software is [] ? throw new InvalidOperationException("The package manager hangs.") : Task.FromResult(Software);

        public void Dispose() => _http.Dispose();

        private NoetrumClientOptions ClientOptions(string key) => new() { BaseUrl = _server, Token = _ => ValueTask.FromResult(key) };
    }
}
