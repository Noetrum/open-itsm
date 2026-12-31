using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Gcp.Tests;

public sealed class GcpInventoryTests : IDisposable
{
    private const string Instances = "projects/web-prod/aggregated/instances?maxResults=500";
    private const string Zone = "https://www.googleapis.com/compute/v1/projects/web-prod/zones/europe-west1-b";

    private readonly FakeGoogle _google = new();
    private readonly GcpOptions _options = new();

    public GcpInventoryTests() => _options.Projects.Add("web-prod");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _google.Dispose();

    private GcpInventory Inventory() =>
        new(new ComputeClient(_google, _ => Task.FromResult("token"), new InstantTime(), NullLogger<ComputeClient>.Instance), Options.Create(_options), NullLogger<GcpInventory>.Instance);

    [Fact]
    public async Task Instances_are_read_from_every_zone_and_page()
    {
        _google.Answer(Instances, $$"""
            { "nextPageToken": "a+b", "items": {
              "zones/europe-west1-b": { "instances": [{
                "id": "18446744073709551615", "name": "web01", "status": "RUNNING", "zone": "{{Zone}}", "machineType": "{{Zone}}/machineTypes/n2-standard-4",
                "networkInterfaces": [{ "networkIP": "10.0.0.4" }, { "networkIP": "10.1.0.4" }],
                "disks": [
                  { "boot": true, "diskSizeGb": "20", "licenses": ["https://www.googleapis.com/compute/v1/projects/debian-cloud/global/licenses/debian-12-bookworm"] },
                  { "diskSizeGb": "375", "type": "SCRATCH" }],
                "metadata": { "items": [{ "key": "startup-script", "value": "secret" }] } }] },
              "zones/us-east1-b": { "warning": { "code": "NO_RESULTS_ON_PAGE" } } } }
            """);
        _google.Answer($"{Instances}&pageToken=a%2Bb", $$"""
            { "items": { "zones/europe-west1-b": { "instances": [
              { "id": "2", "name": "old", "status": "TERMINATED", "zone": "{{Zone}}", "machineType": "{{Zone}}/machineTypes/gone-type" },
              { "id": "3", "name": "web02", "status": "RUNNING", "zone": "{{Zone}}", "machineType": "{{Zone}}/machineTypes/n2-standard-4", "hostname": "web02.example.com" }] } } }
            """);
        _google.Answer("projects/web-prod/zones/europe-west1-b/machineTypes/n2-standard-4", """{ "guestCpus": 4, "memoryMb": 16384 }""");
        _google.Answer("projects/web-prod/zones/europe-west1-b/machineTypes/gone-type", "{}", HttpStatusCode.NotFound);

        var devices = (await Inventory().ReadAsync(Ct)).Devices;

        // Noetrum refuses ids with slashes.
        Assert.All(devices, d => Assert.DoesNotContain('/', d.ExternalId!));

        // A stopped instance still exists.
        Assert.Equal(["gcp:web-prod:18446744073709551615", "gcp:web-prod:2", "gcp:web-prod:3"], devices.Select(d => d.ExternalId));
        var (first, stopped) = (devices[0], devices[1]);
        Assert.Equal(("server", "web01", "Google Compute Engine", "n2-standard-4", true), (first.TypeKey, first.Name, first.Manufacturer, first.Model, first.IsVirtual));
        Assert.Equal(("Debian", "10.0.0.4", 16L, 395L), (first.OperatingSystem, first.IpAddress, first.MemoryGb, first.DiskGb));
        Assert.Equal("web02.example.com", devices[2].HostName);

        // What isn't known is left out rather than guessed.
        Assert.Equal((null, null, null, null), (first.HostName, first.MacAddress, first.SerialNumber, first.CpuCores));
        Assert.Equal((null, null, null, null), (stopped.OperatingSystem, stopped.IpAddress, stopped.MemoryGb, stopped.DiskGb));

        // Each type is asked for once, and every answer was used.
        Assert.Empty(_google.Unused);
        Assert.All(_google.Authorizations, a => Assert.Equal("Bearer token", a));
    }

    [Theory]
    [InlineData("""{ "unreachables": ["zones/europe-west1-b"] }""")]
    [InlineData("""{ "warning": { "code": "PARTIAL_SUCCESS" } }""")]
    [InlineData("""{ "items": { "zones/europe-west1-b": { "warning": { "code": "UNREACHABLE" } } } }""")]
    public async Task An_incomplete_answer_stops_the_run(string answer)
    {
        _google.Answer(Instances, answer);

        await Assert.ThrowsAsync<InvalidDataException>(() => Inventory().ReadAsync(Ct));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task A_project_that_cant_be_read_stops_the_run(HttpStatusCode status)
    {
        _options.Projects.Add("web-test");
        _google.Answer(Instances, "{}");
        _google.Answer("projects/web-test/aggregated/instances?maxResults=500", """{ "error": { "message": "No." } }""", status);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Inventory().ReadAsync(Ct));
        Assert.Equal(status, error.StatusCode);
        Assert.Contains("web-test", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Throttled_requests_are_tried_again_a_few_times()
    {
        _google.Answer(Instances, "{}", HttpStatusCode.TooManyRequests);
        _google.Answer(Instances, "{}");
        Assert.Empty((await Inventory().ReadAsync(Ct)).Devices);

        for (var i = 0; i < ComputeClient.MaxAttempts; i++)
        {
            _google.Answer(Instances, "{}", HttpStatusCode.ServiceUnavailable);
        }

        await Assert.ThrowsAsync<HttpRequestException>(() => Inventory().ReadAsync(Ct));
        Assert.Empty(_google.Unused);
    }

    [Theory]
    [InlineData("web-prod", "Zonal", "web01.europe-west1-b.c.web-prod.internal")]
    [InlineData("web-prod", "Global", "web01.c.web-prod.internal")]
    [InlineData("example.com:web-prod", "Global", "web01.c.web-prod.example.com.internal")]
    [InlineData("web-prod", "Unknown", null)]
    public void Host_names_follow_the_projects_dns(string project, string dns, string? expected)
    {
        _options.InternalDns = Enum.Parse<InternalDns>(dns);

        Assert.Equal(expected, GcpInventory.ToDevice(Instance("e2-small"), project, 0, _options).HostName);
        Assert.Equal("own.example.com", GcpInventory.ToDevice(Instance("e2-small") with { Hostname = "own.example.com" }, project, 0, _options).HostName);
    }

    [Theory]
    [InlineData("c3-highcpu-192-metal", "projects/windows-cloud/global/licenses/windows-server-2025-dc", null, "Windows", false)]
    [InlineData("n1-standard-1", "projects/rhel-cloud/global/licenses/rhel-9-server", null, "Red Hat Enterprise Linux", true)]
    [InlineData("n1-standard-1", "projects/mine/global/licenses/special", "WINDOWS", "Windows", true)]
    [InlineData("n1-standard-1", "projects/mine/global/licenses/special", "UEFI_COMPATIBLE", null, true)]
    public void Systems_and_bare_metal_are_recognised(string type, string license, string? feature, string? system, bool isVirtual)
    {
        var instance = Instance(type) with { Disks = [new GcpDisk(500), new GcpDisk(10, Boot: true, [license], [new GcpOsFeature(feature)])] };

        var device = GcpInventory.ToDevice(instance, "web-prod", 0, _options);

        Assert.Equal((system, isVirtual), (device.OperatingSystem, device.IsVirtual));
    }

    [Theory]
    [InlineData("web-prod", "server", true)]
    [InlineData("example.com:web-prod", "server", true)]
    [InlineData(null, "server", false)]
    [InlineData("Web Prod", "server", false)]
    [InlineData("../web-prod", "server", false)]
    [InlineData("web-prod/zones", "server", false)]
    [InlineData("web-prod", " ", false)]
    public void Settings_are_checked(string? project, string type, bool isValid)
    {
        var options = new GcpOptions { ServerType = type };
        if (project is not null)
        {
            options.Projects.Add(project);
        }

        Assert.Equal(isValid, options.IsValid());
    }

    private static GcpInstance Instance(string type) => new(1, "web01", Zone, $"{Zone}/machineTypes/{type}");

    /// <summary>Answers as Google's API does, by the address asked for.</summary>
    private sealed class FakeGoogle : HttpMessageHandler, IHttpClientFactory
    {
        private readonly Dictionary<string, Queue<(HttpStatusCode Status, string Body)>> _answers = [];

        public List<string?> Authorizations { get; } = [];

        public IEnumerable<string> Unused => _answers.Where(a => a.Value.Count > 0).Select(a => a.Key);

        public void Answer(string path, string body, HttpStatusCode status = HttpStatusCode.OK)
        {
            if (!_answers.TryGetValue(path, out var queue))
            {
                _answers[path] = queue = new();
            }

            queue.Enqueue((status, body));
        }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Authorizations.Add(request.Headers.Authorization?.ToString());
            var (status, body) = _answers[request.RequestUri!.AbsoluteUri.Replace("https://compute.googleapis.com/compute/v1/", string.Empty, StringComparison.Ordinal)].Dequeue();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    /// <summary>Waits end at once.</summary>
    private sealed class InstantTime : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => base.CreateTimer(callback, state, TimeSpan.Zero, period);
    }
}
