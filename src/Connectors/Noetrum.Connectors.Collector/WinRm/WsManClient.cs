using System.Net;
using System.Net.Http.Headers;
using System.Xml;
using System.Xml.Linq;

namespace Noetrum.Connectors.Collector.WinRm;

/// <summary>An instance of a WMI class: its properties, each with one value or, for arrays, several.</summary>
internal sealed class WmiObject(ILookup<string, string> properties)
{
    public string? this[string property] => properties[property].FirstOrDefault();

    public IEnumerable<string> All(string property) => properties[property];
}

/// <summary>The computer answered with an error, such as access denied to a class.</summary>
internal sealed class WsManException(string message) : Exception(message);

/// <summary>Reads WMI classes over WS-Management, the protocol of WinRM. It has no method that changes anything.</summary>
internal sealed class WsManClient(HttpClient http, Uri endpoint)
{
    private const string Cimv2 = "http://schemas.microsoft.com/wbem/wsman/1/wmi/root/cimv2/";
    private const string Enumeration = "http://schemas.xmlsoap.org/ws/2004/09/enumeration";
    private const int ItemsPerPage = 20;
    private const int MaxPages = 20;

    private static readonly XNamespace Soap = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly XNamespace Addressing = "http://schemas.xmlsoap.org/ws/2004/08/addressing";
    private static readonly XNamespace Enum = Enumeration;
    private static readonly XNamespace WsMan = "http://schemas.dmtf.org/wbem/wsman/1/wsman.xsd";
    private static readonly XNamespace Instance = "http://www.w3.org/2001/XMLSchema-instance";

    public async Task<IReadOnlyList<WmiObject>> GetAllAsync(string className, CancellationToken cancellationToken)
    {
        var objects = new List<WmiObject>();
        var answer = await SendAsync(className, "Enumerate", new XElement(Enum + "Enumerate", new XElement(WsMan + "OptimizeEnumeration"), new XElement(WsMan + "MaxElements", ItemsPerPage)), cancellationToken);
        for (var page = 0; ; page++)
        {
            objects.AddRange(answer.Elements().Where(e => e.Name.LocalName == "Items").Elements().Select(Read));
            var context = answer.Element(Enum + "EnumerationContext")?.Value;
            if (string.IsNullOrEmpty(context) || page == MaxPages || answer.Elements().Any(e => e.Name.LocalName == "EndOfSequence"))
            {
                return objects;
            }

            answer = await SendAsync(className, "Pull", new XElement(Enum + "Pull", new XElement(Enum + "EnumerationContext", context), new XElement(Enum + "MaxElements", ItemsPerPage)), cancellationToken);
        }
    }

    private static WmiObject Read(XElement item) =>
        new(item.Elements().Where(p => (string?)p.Attribute(Instance + "nil") != "true").ToLookup(p => p.Name.LocalName, p => p.Value.Trim(), StringComparer.Ordinal));

    /// <summary>The first element of the answer's body.</summary>
    private async Task<XElement> SendAsync(string className, string action, XElement body, CancellationToken cancellationToken)
    {
        var must = new XAttribute(Soap + "mustUnderstand", "true");
        var envelope = new XElement(Soap + "Envelope",
            new XElement(Soap + "Header",
                new XElement(Addressing + "To", endpoint),
                new XElement(WsMan + "ResourceURI", must, Cimv2 + className),
                new XElement(Addressing + "ReplyTo", new XElement(Addressing + "Address", must, "http://schemas.xmlsoap.org/ws/2004/08/addressing/role/anonymous")),
                new XElement(Addressing + "Action", must, $"{Enumeration}/{action}"),
                new XElement(WsMan + "MaxEnvelopeSize", must, 512_000),
                new XElement(Addressing + "MessageID", $"uuid:{Guid.NewGuid()}"),
                new XElement(WsMan + "OperationTimeout", "PT30S")),
            new XElement(Soap + "Body", body));

        using var content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/soap+xml", "utf-8");
        using var response = await http.PostAsync(endpoint, content, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new CredentialRefusedException($"The computer answered {(int)response.StatusCode}.");
        }

        // Errors come as a SOAP fault, with status 500 or 400.
        var answer = await ReadBodyAsync(response, cancellationToken);
        if (answer is null || answer.Name == Soap + "Fault" || !response.IsSuccessStatusCode)
        {
            var reason = answer?.Descendants(Soap + "Text").FirstOrDefault()?.Value.Trim() ?? "No reason given";
            throw new WsManException($"{className}: HTTP {(int)response.StatusCode}. {reason}");
        }

        return answer;
    }

    private static async Task<XElement?> ReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentType?.MediaType != "application/soap+xml")
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { Async = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken);
        return document.Root?.Element(Soap + "Body")?.Elements().FirstOrDefault();
    }
}
