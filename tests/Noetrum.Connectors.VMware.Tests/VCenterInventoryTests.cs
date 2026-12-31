using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Noetrum.Client.Models;

namespace Noetrum.Connectors.VMware.Tests;

public sealed class VCenterInventoryTests : IDisposable
{
    private const string Details = """
        {"guest_OS":"UBUNTU_64","name":"web01","identity":{"name":"web01","bios_uuid":"564d0a1b-2c3d-4e5f-9b1c-0123456789ab","instance_uuid":"5029"},"power_state":"POWERED_ON",
         "disks":{"2000":{"label":"Hard disk 1","capacity":42949672960},"2001":{"label":"Hard disk 2","capacity":10737418240}},
         "nics":{"10000":{"mac_address":"00:50:56:00:00:02"},"4000":{"mac_address":"00:50:56:00:00:01"}}}
        """;

    private readonly FakeVCenter _vCenter = new();
    private readonly VMwareOptions _options = new() { Url = new Uri("https://vcenter.example.com"), UserName = "noetrum@vsphere.local", Password = "secret" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _vCenter.Dispose();

    private async Task<List<DiscoveredDevice>> ReadAsync()
    {
        var options = Options.Create(_options);
        var client = new VCenterClient(_vCenter, options, NullLogger<VCenterClient>.Instance);
        return [.. (await new VCenterInventory(client, options, NullLogger<VCenterInventory>.Instance).ReadAsync(Ct)).Devices];
    }

    [Fact]
    public async Task Machines_and_hosts_are_read_in_one_session()
    {
        _vCenter.Answers["/api/vcenter/host"] = """[{"host":"host-9","name":"esx1.example.com","connection_state":"CONNECTED"},{"host":"host-10","name":"10.0.0.10"}]""";
        _vCenter.Answers["/api/vcenter/vm"] = """[{"vm":"vm-1","name":"web01","power_state":"POWERED_ON","cpu_count":4,"memory_size_MiB":8192}]""";
        _vCenter.Answers["/api/vcenter/vm/vm-1"] = Details;
        _vCenter.Answers["/api/vcenter/vm/vm-1/guest/identity"] = """
            {"name":"UBUNTU_64","family":"LINUX","full_name":{"id":"x","default_message":"Ubuntu Linux (64-bit)","args":[]},"host_name":"web01.example.com","ip_address":"10.0.0.21"}
            """;

        var devices = await ReadAsync();

        Assert.Equal(["vmware:host-9", "vmware:host-10", "vmware:vm-1"], devices.Select(d => d.ExternalId));
        Assert.Equal(("hypervisor_host", "esx1.example.com", null, "VMware ESXi"), (devices[0].TypeKey, devices[0].HostName, devices[0].IpAddress, devices[0].Hypervisor));
        Assert.Equal((null, "10.0.0.10"), (devices[1].HostName, devices[1].IpAddress));
        var vm = devices[2];
        Assert.Equal(("server", "web01", "web01.example.com", "Ubuntu Linux (64-bit)", "10.0.0.21"), (vm.TypeKey, vm.Name, vm.HostName, vm.OperatingSystem, vm.IpAddress));
        Assert.Equal(("VMware-56 4d 0a 1b 2c 3d 4e 5f-9b 1c 01 23 45 67 89 ab", "00:50:56:00:00:01", true), (vm.SerialNumber, vm.MacAddress, vm.IsVirtual));
        Assert.Equal((4L, 8L, 50L), (vm.CpuCores, vm.MemoryGb, vm.DiskGb));
        Assert.Equal((1, 1), (_vCenter.SignIns, _vCenter.SignOuts));
    }

    [Fact]
    public async Task A_machine_that_cannot_be_read_is_still_reported()
    {
        _options.IncludeHosts = false;
        _vCenter.Answers["/api/vcenter/vm"] = """
            [{"vm":"vm-1","name":"lost","power_state":"POWERED_ON"},{"vm":"vm-2","name":"off","power_state":"POWERED_OFF"},{"vm":"vm-3","name":"no-tools","power_state":"POWERED_ON"}]
            """;
        _vCenter.Errors["/api/vcenter/vm/vm-1"] = HttpStatusCode.ServiceUnavailable;
        _vCenter.Answers["/api/vcenter/vm/vm-2"] = Details;
        _vCenter.Answers["/api/vcenter/vm/vm-3"] = Details;
        _vCenter.Errors["/api/vcenter/vm/vm-3/guest/identity"] = HttpStatusCode.ServiceUnavailable;

        var devices = await ReadAsync();

        Assert.Equal(["lost", "off", "no-tools"], devices.Select(d => d.Name));
        Assert.All(devices, d => Assert.Null(d.OperatingSystem));
        Assert.Null(devices[0].SerialNumber);
        Assert.NotNull(devices[1].SerialNumber);
        Assert.DoesNotContain(_vCenter.Requests, r => r is "/api/vcenter/vm/vm-1/guest/identity" or "/api/vcenter/vm/vm-2/guest/identity" or "/api/vcenter/host");
    }

    [Theory]
    [InlineData("/api/vcenter/vm", HttpStatusCode.InternalServerError)]
    [InlineData("/api/vcenter/vm", HttpStatusCode.ServiceUnavailable)]
    [InlineData("/api/vcenter/host", HttpStatusCode.InternalServerError)]
    [InlineData("/api/vcenter/vm/vm-1", HttpStatusCode.Forbidden)]
    public async Task A_list_that_cannot_be_read_stops_the_run_and_ends_the_session(string path, HttpStatusCode status)
    {
        _vCenter.Answers["/api/vcenter/host"] = "[]";
        _vCenter.Answers["/api/vcenter/vm"] = """[{"vm":"vm-1","name":"a","power_state":"POWERED_OFF"}]""";
        _vCenter.Errors[path] = status;

        Assert.Equal(status, (await Assert.ThrowsAsync<HttpRequestException>(ReadAsync)).StatusCode);
        Assert.Equal(1, _vCenter.SignOuts);
    }

    [Fact]
    public async Task An_expired_session_is_replaced_once()
    {
        _vCenter.Answers["/api/vcenter/host"] = _vCenter.Answers["/api/vcenter/vm"] = "[]";
        _vCenter.Expired.Add("session-1");

        Assert.Empty(await ReadAsync());
        Assert.Equal(2, _vCenter.SignIns);

        _vCenter.Expired.UnionWith(["session-3", "session-4"]);
        await Assert.ThrowsAsync<HttpRequestException>(ReadAsync);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void A_missing_uuid_gives_no_serial_number(string? uuid) => Assert.Null(VCenterInventory.Serial(uuid));

    [Theory]
    [InlineData("https://vcenter.example.com", "noetrum@vsphere.local", true)]
    [InlineData("http://vcenter.example.com", "noetrum@vsphere.local", false)]
    [InlineData("https://vcenter.example.com/ui", "noetrum@vsphere.local", false)]
    [InlineData("https://vcenter.example.com", "a:b", false)]
    [InlineData("https://vcenter.example.com", "", false)]
    public void Settings_are_checked(string url, string user, bool isValid) =>
        Assert.Equal(isValid, new VMwareOptions { Url = new Uri(url), UserName = user, Password = "secret" }.IsValid());

    private sealed class FakeVCenter : HttpMessageHandler, IHttpClientFactory
    {
        public Dictionary<string, string> Answers { get; } = [];

        public Dictionary<string, HttpStatusCode> Errors { get; } = [];

        public HashSet<string> Expired { get; } = [];

        public List<string> Requests { get; } = [];

        public int SignIns { get; private set; }

        public int SignOuts { get; private set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("/api/session", path);
                Assert.Equal($"Basic {Convert.ToBase64String("noetrum@vsphere.local:secret"u8)}", request.Headers.Authorization?.ToString());
                return Answer(HttpStatusCode.Created, $"\"session-{++SignIns}\"");
            }

            Assert.Null(request.Headers.Authorization);
            var session = Assert.Single(request.Headers.GetValues("vmware-api-session-id"));
            if (request.Method == HttpMethod.Delete)
            {
                SignOuts++;
                return Answer(HttpStatusCode.NoContent, string.Empty);
            }

            Requests.Add(path);
            return Expired.Contains(session) ? Answer(HttpStatusCode.Unauthorized, "{}")
                : Errors.TryGetValue(path, out var error) ? Answer(error, "{}")
                : Answer(HttpStatusCode.OK, Answers[path]);
        }

        private static Task<HttpResponseMessage> Answer(HttpStatusCode status, string body) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}
