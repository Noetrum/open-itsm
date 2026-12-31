using System.Net;
using System.Text;
using Amazon.EC2;
using Amazon.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Aws.Tests;

public sealed class AwsInventoryTests : IDisposable
{
    private const string Role1 = "arn:aws:iam::111111111111:role/noetrum";
    private const string Role2 = "arn:aws:iam::222222222222:role/noetrum";

    private readonly FakeAws _aws = new();
    private readonly AwsOptions _options = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _aws.Dispose();

    private AwsInventory Inventory()
    {
        var options = Options.Create(_options);
        return new AwsInventory(new AwsClients(_aws, () => new BasicAWSCredentials("OWNKEY", "secret"), options), options, NullLogger<AwsInventory>.Instance);
    }

    [Fact]
    public async Task Instances_are_read_from_every_enabled_region_and_page()
    {
        _aws.Answer("ec2.us-east-1", "DescribeRegions", "<regionInfo><item><regionName>eu-west-1</regionName></item><item><regionName>us-east-1</regionName></item></regionInfo>");
        _aws.Answer("ec2.eu-west-1", "DescribeInstances", Instances("""
            <item><instanceId>i-1</instanceId><instanceState><name>running</name></instanceState><instanceType>m5.xlarge</instanceType>
              <privateIpAddress>10.0.0.4</privateIpAddress><platformDetails>Red Hat Enterprise Linux with High Availability</platformDetails>
              <cpuOptions><coreCount>2</coreCount><threadsPerCore>2</threadsPerCore></cpuOptions><tagSet><item><key>Team</key><value>x</value></item><item><key>Name</key><value> web01 </value></item></tagSet>
              <networkInterfaceSet>
                <item><macAddress>0a:00:00:00:00:02</macAddress><attachment><deviceIndex>1</deviceIndex><networkCardIndex>0</networkCardIndex></attachment></item>
                <item><macAddress>0a:00:00:00:00:01</macAddress><attachment><deviceIndex>0</deviceIndex><networkCardIndex>0</networkCardIndex></attachment></item>
              </networkInterfaceSet></item>
            """, next: "page2"));
        _aws.Answer("ec2.eu-west-1", "DescribeInstances", Instances("""
            <item><instanceId>i-2</instanceId><instanceState><name>stopped</name></instanceState><instanceType>t3.nano</instanceType></item>
            <item><instanceId>i-3</instanceId><instanceState><name>terminated</name></instanceState><instanceType>t3.nano</instanceType></item>
            <item><instanceId>i-4</instanceId><instanceState><name>shutting-down</name></instanceState><instanceType>t3.nano</instanceType></item>
            """));
        _aws.Answer("ec2.eu-west-1", "DescribeInstanceTypes", """
            <instanceTypeSet><item><instanceType>m5.xlarge</instanceType><memoryInfo><sizeInMiB>16384</sizeInMiB></memoryInfo></item>
            <item><instanceType>t3.nano</instanceType><memoryInfo><sizeInMiB>512</sizeInMiB></memoryInfo></item></instanceTypeSet>
            """);
        _aws.Answer("ec2.eu-west-1", "DescribeVolumes", """
            <volumeSet><item><size>30</size><attachmentSet><item><instanceId>i-1</instanceId></item></attachmentSet></item>
            <item><size>100</size><attachmentSet><item><instanceId>i-1</instanceId></item></attachmentSet></item><item><size>500</size></item></volumeSet>
            """);
        _aws.Answer("ec2.us-east-1", "DescribeInstances", Instances(string.Empty));

        var devices = (await Inventory().ReadAsync(Ct)).Devices;

        Assert.Equal(["aws:i-1", "aws:i-2"], devices.Select(d => d.ExternalId));
        var (first, second) = (devices[0], devices[1]);
        Assert.Equal(("server", "web01", "Amazon EC2", "m5.xlarge", true), (first.TypeKey, first.Name, first.Manufacturer, first.Model, first.IsVirtual));
        Assert.Equal(("Red Hat Enterprise Linux", "10.0.0.4", "0a:00:00:00:00:01"), (first.OperatingSystem, first.IpAddress, first.MacAddress));
        Assert.Equal((2L, 16L, 130L), (first.CpuCores, first.MemoryGb, first.DiskGb));

        // What isn't known is left out rather than guessed.
        Assert.Equal(("i-2", null, null, null), (second.Name, second.OperatingSystem, second.IpAddress, second.MacAddress));
        Assert.Equal((null, null, null), (second.CpuCores, second.MemoryGb, second.DiskGb));

        Assert.Contains(_aws.Requests, r => r.Body.Contains("NextToken=page2", StringComparison.Ordinal));
        Assert.All(_aws.Requests, r => Assert.Contains("Credential=OWNKEY/", r.Authorization, StringComparison.Ordinal));
        Assert.True(_aws.IsDone);
    }

    [Fact]
    public async Task Each_role_is_assumed_and_an_account_found_twice_counts_once()
    {
        _options.Roles.Add(Role1);
        _options.Roles.Add(Role2);
        _options.ExternalId = "noetrum-1";
        _options.HomeRegion = "eu-west-1";
        _options.Regions.Add("eu-central-1");
        foreach (var key in new[] { "ROLEKEY1", "ROLEKEY2" })
        {
            _aws.Answer("sts.eu-west-1", "AssumeRole", $"""
                <AssumeRoleResult><Credentials><AccessKeyId>{key}</AccessKeyId><SecretAccessKey>s</SecretAccessKey><SessionToken>t</SessionToken><Expiration>2100-01-01T00:00:00Z</Expiration></Credentials></AssumeRoleResult>
                """, "https://sts.amazonaws.com/doc/2011-06-15/");
            _aws.Answer("ec2.eu-central-1", "DescribeInstances", Instances("<item><instanceId>i-1</instanceId><instanceState><name>running</name></instanceState><instanceType>m5.large</instanceType></item>"));
            _aws.Answer("ec2.eu-central-1", "DescribeInstanceTypes", "<instanceTypeSet/>");
            _aws.Answer("ec2.eu-central-1", "DescribeVolumes", "<volumeSet/>");
        }

        Assert.Equal("aws:i-1", Assert.Single((await Inventory().ReadAsync(Ct)).Devices).ExternalId);

        var assumed = _aws.Requests.Where(r => r.Action == "AssumeRole").ToList();
        Assert.Equal([Role1, Role2], assumed.Select(r => r.Field("RoleArn")));
        Assert.All(assumed, r => Assert.Equal("noetrum-1", r.Field("ExternalId")));
        Assert.All(assumed, r => Assert.Contains("Credential=OWNKEY/", r.Authorization, StringComparison.Ordinal));
        Assert.Equal(
            ["ROLEKEY1", "ROLEKEY2"],
            _aws.Requests.Where(r => r.Action == "DescribeInstances").Select(r => r.Authorization.Split("Credential=")[1].Split('/')[0]));
        Assert.True(_aws.IsDone);
    }

    [Fact]
    public async Task A_region_that_cant_be_read_stops_the_run()
    {
        _options.Regions.Add("eu-west-1");
        _options.Regions.Add("eu-north-1");
        _aws.Answer("ec2.eu-west-1", "DescribeInstances", Instances(string.Empty));
        _aws.Refuse("ec2.eu-north-1", "DescribeInstances");

        var error = await Assert.ThrowsAsync<AmazonEC2Exception>(() => Inventory().ReadAsync(Ct));
        Assert.Equal("UnauthorizedOperation", error.ErrorCode);
    }

    [Fact]
    public async Task No_regions_at_all_stops_the_run()
    {
        _aws.Answer("ec2.us-east-1", "DescribeRegions", "<regionInfo/>");

        await Assert.ThrowsAsync<InvalidDataException>(() => Inventory().ReadAsync(Ct));
    }

    [Theory]
    [InlineData("m5.large", "windows", "Windows with SQL Server Standard", "Windows", true)]
    [InlineData("m5.metal", null, "Linux/UNIX", "Linux", false)]
    [InlineData("mac2.metal", null, "Linux/UNIX", "macOS", false)]
    [InlineData("c7i.metal-24xl", null, "Ubuntu Pro", "Ubuntu Pro", false)]
    public void Systems_and_bare_metal_are_recognised(string type, string? platform, string details, string system, bool isVirtual)
    {
        var instance = new Amazon.EC2.Model.Instance { InstanceId = "i-1", InstanceType = type, PlatformDetails = details };
        if (platform is not null)
        {
            instance.Platform = platform;
        }

        var device = AwsInventory.ToDevice(instance, 0, 0, "server");

        Assert.Equal((system, isVirtual), (device.OperatingSystem, device.IsVirtual));
    }

    [Theory]
    [InlineData(null, null, "us-east-1", "server", true)]
    [InlineData(Role1, "eu-west-1", "us-gov-west-1", "server", true)]
    [InlineData("arn:aws-us-gov:iam::111111111111:role/path/noetrum", "ap-southeast-2", "us-gov-west-1", "server", true)]
    [InlineData("arn:aws:iam::111111111111:user/noetrum", null, "us-east-1", "server", false)]
    [InlineData("noetrum", null, "us-east-1", "server", false)]
    [InlineData(null, "Ireland", "us-east-1", "server", false)]
    [InlineData(null, "eu-west-1.example.com", "us-east-1", "server", false)]
    [InlineData(null, null, "", "server", false)]
    [InlineData(null, null, "us-east-1", " ", false)]
    public void Settings_are_checked(string? role, string? region, string home, string type, bool isValid)
    {
        var options = new AwsOptions { HomeRegion = home, ServerType = type };
        if (role is not null)
        {
            options.Roles.Add(role);
        }

        if (region is not null)
        {
            options.Regions.Add(region);
        }

        Assert.Equal(isValid, options.IsValid());
    }

    private static string Instances(string items, string? next = null) =>
        $"<reservationSet><item><instancesSet>{items}</instancesSet></item></reservationSet>{(next is null ? null : $"<nextToken>{next}</nextToken>")}";

    private sealed record AwsRequest(string Action, string Body, string Authorization)
    {
        public string? Field(string name) =>
            Body.Split('&').Select(p => p.Split('=')).Where(p => p[0] == name).Select(p => Uri.UnescapeDataString(p[1])).FirstOrDefault();
    }

    /// <summary>Answers as AWS does, in XML, below the real SDK.</summary>
    private sealed class FakeAws : HttpMessageHandler, IHttpClientFactory
    {
        private readonly Dictionary<(string Host, string Action), Queue<(HttpStatusCode Status, string Body)>> _answers = [];

        public List<AwsRequest> Requests { get; } = [];

        public bool IsDone => _answers.Values.All(a => a.Count == 0);

        public void Answer(string host, string action, string content, string xmlns = "http://ec2.amazonaws.com/doc/2016-11-15/") =>
            Add(host, action, HttpStatusCode.OK, $"""<{action}Response xmlns="{xmlns}">{content}</{action}Response>""");

        public void Refuse(string host, string action) =>
            Add(host, action, HttpStatusCode.Forbidden, "<Response><Errors><Error><Code>UnauthorizedOperation</Code><Message>No.</Message></Error></Errors><RequestID>1</RequestID></Response>");

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            var sent = new AwsRequest(string.Empty, body, request.Headers.GetValues("Authorization").Single());
            sent = sent with { Action = sent.Field("Action")! };
            Requests.Add(sent);
            var (status, answer) = _answers[(request.RequestUri!.Host.Replace(".amazonaws.com", string.Empty, StringComparison.Ordinal), sent.Action)].Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(answer, Encoding.UTF8, "text/xml") };
        }

        private void Add(string host, string action, HttpStatusCode status, string body)
        {
            if (!_answers.TryGetValue((host, action), out var queue))
            {
                _answers[(host, action)] = queue = new();
            }

            queue.Enqueue((status, body));
        }
    }
}
