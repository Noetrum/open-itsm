using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Connectors.Devices;

namespace Noetrum.Connectors.Jamf.Tests;

public sealed class JamfInventoryTests : IDisposable
{
    private const string Empty = """{"totalCount":0,"results":[]}""";

    private readonly FakeJamf _jamf = new();
    private readonly JamfOptions _options = new() { Url = new Uri("https://example.jamfcloud.com"), ClientId = "app", ClientSecret = "secret" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _jamf.Dispose();

    private Task<Inventory> ReadAsync()
    {
        var options = Options.Create(_options);
        return new JamfInventory(new JamfClient(_jamf, options, new FakeTimeProvider(), NullLogger<JamfClient>.Instance), options).ReadAsync(Ct);
    }

    private static string Mac(int id, string? serial = null, string managed = "true", string enrollment = "supervised") =>
        $$$"""{"id":"{{{id}}}","general":{"name":"mac{{{id}}}","appleEnrollmentType":"{{{enrollment}}}","remoteManagement":{"managed": {{{managed}}} }},"hardware":{"serialNumber":"{{{serial}}}"}}""";

    private static string List(int total, params string[] results) => $$"""{"totalCount":{{total}},"results":[{{string.Join(',', results)}}]}""";

    [Fact]
    public async Task Macs_are_read_with_the_applications_everyone_has()
    {
        _jamf.Computers.Enqueue(List(1, """
            {"id":"7","udid":"U","general":{"name":"Design 7","lastIpAddress":"203.0.113.9","lastReportedIpV4":"10.0.0.7","appleEnrollmentType":"supervised","remoteManagement":{"managed":true}},
             "hardware":{"make":"Apple","model":"MacBook Pro (14-inch, 2023)","modelIdentifier":"Mac14,9","serialNumber":"C02ABC123","coreCount":10,"totalRamMegabytes":16384,
               "networkAdapterType":"Ethernet","macAddress":"00:00:5E:00:53:01","altNetworkAdapterType":"IEEE80211","altMacAddress":"00:00:5E:00:53:02"},
             "operatingSystem":{"name":"macOS","version":"26.1"},
             "storage":{"disks":[{"sizeMegabytes":2000000,"partitions":[{"partitionType":"OTHER"}]},{"sizeMegabytes":500277,"partitions":[{"partitionType":"BOOT"}]}]},
             "applications":[
               {"name":"Numbers.app","path":"/Applications/Numbers.app","version":"7032","cfBundleShortVersionString":"14.2"},
               {"name":"Editor.app","path":"/Applications/Tools/Editor.app","version":"3"},
               {"name":"Game.app","path":"/Users/someone/Applications/Game.app","version":"1"}]}
            """));
        _jamf.Mobiles.Enqueue(Empty);

        var (devices, software) = await ReadAsync();

        var mac = Assert.Single(devices);
        Assert.Equal(("serial:C02ABC123", "computer", "Design 7", "C02ABC123"), (mac.ExternalId, mac.TypeKey, mac.Name, mac.SerialNumber));
        Assert.Equal(("Apple", "MacBook Pro (14-inch, 2023)", "macOS", "26.1"), (mac.Manufacturer, mac.Model, mac.OperatingSystem, mac.OsVersion));
        Assert.Equal(("10.0.0.7", "00:00:5E:00:53:02", 10L, 16L, 500L), (mac.IpAddress, mac.MacAddress, mac.CpuCores, mac.MemoryGb, mac.DiskGb));
        Assert.Equal([new SoftwareEntry("Numbers", "14.2", null), new SoftwareEntry("Editor", "3", null)], software["serial:C02ABC123"]);
        Assert.Equal("https://example.jamfcloud.com/api/v1/oauth/token", Assert.Single(_jamf.TokenUrls));
    }

    [Fact]
    public async Task Phones_and_tablets_are_read_without_their_applications()
    {
        _jamf.Computers.Enqueue(Empty);
        _jamf.Mobiles.Enqueue(List(2, """
            {"mobileDeviceId":"1","deviceType":"iOS","general":{"displayName":"Desk iPad","osVersion":"26.0","ipAddress":"203.0.113.9","managed":true,"deviceOwnershipType":"Institutional"},
             "hardware":{"model":"iPad Air (5th generation)","serialNumber":"DMPABC","wifiMacAddress":"00:00:5E:00:53:03"}}
            """, """
            {"mobileDeviceId":"2","deviceType":"tvOS","general":{"displayName":"","managed":true},"hardware":{"model":"Apple TV 4K"}}
            """));

        var (devices, software) = await ReadAsync();

        Assert.Equal(["serial:DMPABC", "jamf:mobile:2"], devices.Select(d => d.ExternalId));
        Assert.Equal(["Desk iPad", "Apple TV 4K 2"], devices.Select(d => d.Name));
        Assert.Equal(["iPadOS", "tvOS"], devices.Select(d => d.OperatingSystem));
        Assert.All(devices, d => Assert.Equal(("mobile_device", null), (d.TypeKey, d.IpAddress)));
        Assert.Empty(software);
        Assert.DoesNotContain(_jamf.Requests, r => r.Contains("mobile-devices", StringComparison.Ordinal) && r.Contains("APPLICATIONS", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unmanaged_and_personal_devices_are_left_out()
    {
        _jamf.Computers.Enqueue(List(3, Mac(1), Mac(2, managed: "false"), Mac(3, enrollment: "user")));
        _jamf.Mobiles.Enqueue(List(2,
            """{"mobileDeviceId":"4","deviceType":"iOS","general":{"managed":true,"deviceOwnershipType":"AccountDrivenUserEnrollment"}}""",
            """{"mobileDeviceId":"5","deviceType":"iOS","general":{"managed":true,"deviceOwnershipType":"Institutional","appleEnrollmentType":"user"}}"""));

        Assert.Equal(["jamf:computer:1"], (await ReadAsync()).Devices.Select(d => d.ExternalId));
    }

    [Fact]
    public async Task Of_two_records_with_one_serial_number_the_newest_counts()
    {
        _jamf.Computers.Enqueue(List(3, Mac(10, "C02SAME"), Mac(9, "C02SAME"), Mac(11, "C02OTHER")));
        _jamf.Mobiles.Enqueue(Empty);

        Assert.Equal(["mac10", "mac11"], (await ReadAsync()).Devices.Select(d => d.Name));
    }

    [Fact]
    public async Task All_pages_are_read()
    {
        _jamf.Computers.Enqueue(List(3, Mac(1), Mac(2)));
        _jamf.Computers.Enqueue(List(3, Mac(3)));
        _options.IncludeMobileDevices = false;
        _options.ReadSoftware = false;

        Assert.Equal(3, (await ReadAsync()).Devices.Count);
        Assert.Equal(["0", "1"], _jamf.Requests.Select(r => r.Split("&page=")[1].Split('&')[0]));
        Assert.All(_jamf.Requests, r => Assert.DoesNotContain("APPLICATIONS", r, StringComparison.Ordinal));
    }

    public static TheoryData<string[]> IncompleteLists => new(
        [List(3, Mac(1), Mac(2)), List(2)],
        [List(3, Mac(1), Mac(2)), List(3)],
        [List(3, Mac(1), Mac(2)), List(3, Mac(2))],
        [List(1, Mac(1, managed: "null"))],
        ["{}"]);

    [Theory]
    [MemberData(nameof(IncompleteLists))]
    public async Task A_list_that_is_incomplete_or_changes_stops_the_run(string[] pages)
    {
        foreach (var page in pages)
        {
            _jamf.Computers.Enqueue(page);
        }

        _jamf.Mobiles.Enqueue(Empty);

        await Assert.ThrowsAsync<InvalidDataException>(ReadAsync);
    }

    [Theory]
    [InlineData("https://example.jamfcloud.com", "computer", true)]
    [InlineData("https://jamf.example.com:8443/", "computer", true)]
    [InlineData("http://example.jamfcloud.com", "computer", false)]
    [InlineData("https://example.jamfcloud.com/api", "computer", false)]
    [InlineData("https://example.jamfcloud.com", " ", false)]
    [InlineData(null, "computer", false)]
    public void Settings_are_checked(string? url, string type, bool isValid) =>
        Assert.Equal(isValid, new JamfOptions { Url = url is null ? null : new Uri(url), ClientId = "app", ClientSecret = "secret", ComputerType = type }.IsValid());

    private sealed class FakeJamf : HttpMessageHandler, IHttpClientFactory
    {
        public Queue<string> Computers { get; } = new();

        public Queue<string> Mobiles { get; } = new();

        public List<string> Requests { get; } = [];

        public List<string> TokenUrls { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!;
            string answer;
            if (request.Method == HttpMethod.Post)
            {
                TokenUrls.Add(url.ToString());
                answer = """{"access_token":"t","expires_in":599}""";
            }
            else
            {
                Assert.Equal("Bearer t", request.Headers.Authorization?.ToString());
                Requests.Add(url.ToString());
                answer = (url.AbsolutePath == "/api/v4/computers-inventory" ? Computers : Mobiles).Dequeue();
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") });
        }
    }
}
