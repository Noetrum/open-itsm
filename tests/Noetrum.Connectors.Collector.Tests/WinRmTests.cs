using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Noetrum.Connectors.Collector.WinRm;

namespace Noetrum.Connectors.Collector.Tests;

public sealed class WinRmTests
{
    private static readonly Uri Endpoint = new("https://pc1.example.com:5986/wsman");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Envelope(string body) => $"""
        <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope" xmlns:n="http://schemas.xmlsoap.org/ws/2004/09/enumeration" xmlns:w="http://schemas.dmtf.org/wbem/wsman/1/wsman.xsd" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><s:Header/><s:Body>{body}</s:Body></s:Envelope>
        """;

    private static string All(string className, string properties) =>
        Envelope($"<n:EnumerateResponse><n:EnumerationContext/><w:Items><p:{className} xmlns:p=\"urn:p\">{properties}</p:{className}></w:Items><w:EndOfSequence/></n:EnumerateResponse>");

    [Fact]
    public async Task Reads_a_computer()
    {
        using var handler = new FakeWsMan(name => name switch
        {
            "Win32_OperatingSystem" => All(name, "<p:Caption>Microsoft Windows Server 2025 Standard</p:Caption><p:Version>10.0.26100</p:Version><p:ProductType>3</p:ProductType>"),
            "Win32_ComputerSystem" => All(name, "<p:DNSHostName>PC1</p:DNSHostName><p:Domain>example.com</p:Domain><p:PartOfDomain>true</p:PartOfDomain><p:Manufacturer>Microsoft Corporation</p:Manufacturer><p:Model>Virtual Machine</p:Model><p:TotalPhysicalMemory>17179398144</p:TotalPhysicalMemory>"),
            "Win32_BIOS" => All(name, "<p:SerialNumber>1234-5678-9012</p:SerialNumber>"),
            "Win32_ComputerSystemProduct" => All(name, "<p:UUID>4C4C4544-0034-4A10-8056-B7C04F4B3332</p:UUID>"),
            "Win32_Processor" => All(name, "<p:NumberOfCores>8</p:NumberOfCores>"),
            "Win32_DiskDrive" => All(name, "<p:InterfaceType>SCSI</p:InterfaceType><p:Size>136363046400</p:Size>"),
            _ => All(name, "<p:IPAddress>10.0.0.8</p:IPAddress><p:IPAddress>fe80::1</p:IPAddress><p:IPEnabled>true</p:IPEnabled><p:MACAddress>00:15:5D:00:00:01</p:MACAddress><p:DHCPServer xsi:nil=\"true\"/>"),
        });
        using var http = new HttpClient(handler);
        var client = new WsManClient(http, Endpoint);
        Assert.Equal(
            new Finding
            {
                Kind = DeviceKind.Server,
                SerialNumber = "1234-5678-9012",
                MachineId = "4C4C4544-0034-4A10-8056-B7C04F4B3332",
                MacAddress = "00:15:5D:00:00:01",
                HostName = "PC1.example.com",
                Manufacturer = "Microsoft Corporation",
                Model = "Virtual Machine",
                OperatingSystem = "Microsoft Windows Server 2025 Standard",
                OsVersion = "10.0.26100",
                DiskGb = 136,
                CpuCores = 8,
                MemoryGb = 16,
                IsVirtual = true,
            }, await WindowsFacts.ReadAsync(name => client.GetAllAsync(name, Ct), IPAddress.Parse("10.0.0.8")));
    }

    [Fact]
    public async Task Reads_further_pages()
    {
        var page = 0;
        using var handler = new FakeWsMan(_ => page++ == 0
            ? Envelope("<n:EnumerateResponse><n:EnumerationContext>uuid:7</n:EnumerationContext><w:Items><a><Size>1</Size></a></w:Items></n:EnumerateResponse>")
            : Envelope("<n:PullResponse><n:Items><a><Size>2</Size></a></n:Items><n:EndOfSequence/></n:PullResponse>"));
        using var http = new HttpClient(handler);
        Assert.Equal(["1", "2"], (await new WsManClient(http, Endpoint).GetAllAsync("Win32_DiskDrive", Ct)).Select(o => o["Size"]));
        Assert.Contains("uuid:7", handler.Requests[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explains_a_fault_and_refuses_a_DTD()
    {
        using var faults = new FakeWsMan(_ => Envelope("<s:Fault><s:Reason><s:Text>Access is denied.</s:Text></s:Reason></s:Fault>"), HttpStatusCode.InternalServerError);
        using var http = new HttpClient(faults);
        var error = await Assert.ThrowsAsync<WsManException>(() => new WsManClient(http, Endpoint).GetAllAsync("Win32_BIOS", Ct));
        Assert.Contains("Access is denied.", error.Message, StringComparison.Ordinal);

        using var bomb = new FakeWsMan(_ => "<!DOCTYPE a [<!ENTITY x 'y'>]><a>&x;</a>");
        using var http2 = new HttpClient(bomb);
        await Assert.ThrowsAsync<System.Xml.XmlException>(() => new WsManClient(http2, Endpoint).GetAllAsync("Win32_BIOS", Ct));
    }

    [Fact]
    public async Task Does_not_talk_to_a_computer_without_a_trusted_certificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var selfSigned = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UnixEpoch, new DateTimeOffset(2090, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using var certificate = X509CertificateLoader.LoadPkcs12(selfSigned.Export(X509ContentType.Pkcs12), null);
        var requests = 0;
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelHttpsConfiguration().ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(certificate)));
        await using var app = builder.Build();
        app.Run(context =>
        {
            Interlocked.Increment(ref requests);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        });
        await app.StartAsync(Ct);
        var port = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()).Port;

        var scan = Options.Create(new ScanOptions());
        var options = new WinRmOptions { Port = port, Credentials = { new WinRmCredential { Name = "domain", UserName = "u", Password = "p" } } };
        using var guard = new PasswordGuard(NullLogger<PasswordGuard>.Instance);
        var probe = new WinRmProbe(new NetworkTools(scan, NullLogger<NetworkTools>.Instance), guard, Options.Create(options), scan, NullLogger<WinRmProbe>.Instance);
        Assert.Null(await probe.ReadAsync(IPAddress.Loopback, Ct));
        Assert.Equal(0, requests);
    }

    private sealed class FakeWsMan(Func<string, string> answer, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Requests.Add(body);
            var className = XDocument.Parse(body).Descendants().Single(e => e.Name.LocalName == "ResourceURI").Value.Split('/')[^1];
            var content = new StringContent(answer(className));
            content.Headers.ContentType = new MediaTypeHeaderValue("application/soap+xml", "utf-8");
            return new HttpResponseMessage(status) { Content = content };
        }
    }
}
