using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Noetrum.Connectors.Azure.Tests;

public sealed class AzureInventoryTests : IDisposable
{
    private const string Tenant = "11111111-1111-1111-1111-111111111111";
    private const string Vm1 = "aaaaaaaa-0000-0000-0000-000000000001";
    private const string Vm2 = "aaaaaaaa-0000-0000-0000-000000000002";

    private readonly FakeAzure _azure = new();
    private readonly AzureOptions _options = new() { TenantId = Tenant, ClientId = "app", ClientSecret = "secret" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _azure.Dispose();

    private AzureInventory Inventory()
    {
        var options = Options.Create(_options);
        return new AzureInventory(new ResourceGraphClient(_azure, options, new FakeTimeProvider(), NullLogger<ResourceGraphClient>.Instance), options);
    }

    [Fact]
    public async Task Machines_are_read_with_their_primary_network_interface()
    {
        _azure.Answers.Enqueue($$"""
            {"totalRecords":2,"count":1,"resultTruncated":"false","$skipToken":"page2","data":[
              {"id":"/subscriptions/s/vm1","name":"vm1","vmId":"{{Vm1.ToUpperInvariant()}}","size":"Standard_D4s_v5","computerName":"web01","osName":"ubuntu","osVersion":"24.04","osType":"Linux",
               "osDiskGb":30,"dataDisks":[{"lun":0,"diskSizeGB":100},{"lun":1}]}]}
            """);
        _azure.Answers.Enqueue($$"""
            {"totalRecords":2,"count":1,"resultTruncated":"false","data":[
              {"id":"/subscriptions/s/vm2","name":"vm2","vmId":"{{Vm2}}","size":"Standard_B1s","computerName":"","osName":"","osVersion":"9","osType":"Windows","osDiskGb":null,"dataDisks":[]}]}
            """);
        _azure.Answers.Enqueue("""
            {"totalRecords":2,"count":2,"resultTruncated":"false","data":[
              {"id":"/subscriptions/s/nic0","machineId":"/subscriptions/s/vm1","isPrimary":false,"macAddress":"00-0D-3A-00-00-01","ipConfigurations":[{"properties":{"privateIPAddress":"10.0.0.9","primary":true}}]},
              {"id":"/subscriptions/s/nic1","machineId":"/subscriptions/s/vm1","isPrimary":true,"macAddress":"00-0D-3A-00-00-02","ipConfigurations":[
                {"properties":{"privateIPAddress":"10.0.0.5","primary":false}},{"properties":{"privateIPAddress":"10.0.0.4","primary":true}}]}]}
            """);

        var devices = (await Inventory().ReadAsync(Ct)).Devices;

        Assert.Equal([$"azure:{Vm1}", $"azure:{Vm2}"], devices.Select(d => d.ExternalId));
        var (first, second) = (devices[0], devices[1]);
        Assert.Equal(("server", "vm1", "web01", "Standard_D4s_v5", true), (first.TypeKey, first.Name, first.HostName, first.Model, first.IsVirtual));
        Assert.Equal(("ubuntu", "24.04", "10.0.0.4", "00-0D-3A-00-00-02", 130L), (first.OperatingSystem, first.OsVersion, first.IpAddress, first.MacAddress, first.DiskGb));

        // A machine that never ran: what isn't known is left out rather than guessed.
        Assert.Equal(("Windows", null, null, null, null, null), (second.OperatingSystem, second.OsVersion, second.HostName, second.IpAddress, second.MacAddress, second.DiskGb));

        Assert.Equal([null, "page2", null], _azure.Queries.Select(q => (string?)q["options"]!["$skipToken"]));
        Assert.All(_azure.Queries, q => Assert.Null(q["subscriptions"]));
        Assert.Equal($"https://login.microsoftonline.com/{Tenant}/oauth2/v2.0/token", Assert.Single(_azure.TokenRequests).Url);
        Assert.Contains("scope=https%3A%2F%2Fmanagement.azure.com%2F.default", _azure.TokenRequests[0].Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"totalRecords":5,"count":0,"resultTruncated":"true","data":[]}""")]
    [InlineData("""{"totalRecords":5,"count":0,"resultTruncated":"false","data":[]}""")]
    [InlineData("""{"totalRecords":0}""")]
    [InlineData("""{"totalRecords":1,"resultTruncated":"false","data":[{"id":"/x","name":"x","vmId":""}]}""")]
    public async Task An_incomplete_answer_stops_the_run(string answer)
    {
        _azure.Answers.Enqueue(answer);
        _azure.Answers.Enqueue("""{"totalRecords":0,"resultTruncated":"false","data":[]}""");

        await Assert.ThrowsAsync<InvalidDataException>(() => Inventory().ReadAsync(Ct));
    }

    [Fact]
    public async Task Only_the_chosen_subscriptions_are_read()
    {
        _options.Subscriptions.Add(Vm1);
        _azure.Answers.Enqueue("""{"totalRecords":0,"resultTruncated":"false","data":[]}""");
        _azure.Answers.Enqueue("""{"totalRecords":0,"resultTruncated":"false","data":[]}""");

        Assert.Empty((await Inventory().ReadAsync(Ct)).Devices);
        Assert.All(_azure.Queries, q => Assert.Equal([Vm1], q["subscriptions"]!.AsArray().Select(s => (string?)s)));
    }

    [Theory]
    [InlineData("contoso.com", "https://management.azure.com/", null, false)]
    [InlineData(Tenant, "http://management.azure.com/", null, false)]
    [InlineData(Tenant, "https://management.azure.com/path", null, false)]
    [InlineData(Tenant, "https://management.azure.com/", "production", false)]
    [InlineData(Tenant, "https://management.usgovcloudapi.net/", Vm1, true)]
    public void Settings_are_checked(string tenant, string url, string? subscription, bool isValid)
    {
        var options = new AzureOptions { TenantId = tenant, ClientId = "app", ClientSecret = "secret", ManagementUrl = new Uri(url) };
        if (subscription is not null)
        {
            options.Subscriptions.Add(subscription);
        }

        Assert.Equal(isValid, options.IsValid());
    }

    private sealed class FakeAzure : HttpMessageHandler, IHttpClientFactory
    {
        public Queue<string> Answers { get; } = new();

        public List<JsonObject> Queries { get; } = [];

        public List<(string Url, string Body)> TokenRequests { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            string answer;
            if (request.RequestUri!.Host.StartsWith("login.", StringComparison.Ordinal))
            {
                TokenRequests.Add((request.RequestUri.ToString(), body));
                answer = """{"access_token":"t","expires_in":3600}""";
            }
            else
            {
                Assert.Equal("Bearer t", request.Headers.Authorization?.ToString());
                Queries.Add(JsonNode.Parse(body)!.AsObject());
                answer = Answers.Dequeue();
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
