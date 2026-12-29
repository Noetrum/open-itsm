using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Noetrum.Connectors.Jira.Tests;

/// <summary>Stands in for Jira. Answers with <see cref="Answers"/> in turn, then an empty object.</summary>
internal sealed class FakeJira : HttpMessageHandler, IHttpClientFactory
{
    public Queue<Func<HttpResponseMessage>> Answers { get; } = [];

    public List<(string Request, string? Authorization, JsonNode? Body)> Received { get; } = [];

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    public void Answer(HttpStatusCode status, string body = "{}") =>
        Answers.Enqueue(() => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
        Received.Add(($"{request.Method} {request.RequestUri}", request.Headers.Authorization?.ToString(), body));
        return Answers.TryDequeue(out var answer) ? answer() : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
    }
}
