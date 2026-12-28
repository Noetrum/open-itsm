using System.Net;
using System.Text.Json.Nodes;

namespace Noetrum.Connectors.Chat.Tests;

/// <summary>Stands in for Teams and Slack. Answers with <see cref="Answers"/> in turn, then 200.</summary>
internal sealed class FakeChat : HttpMessageHandler, IHttpClientFactory
{
    public Queue<Func<HttpResponseMessage>> Answers { get; } = [];

    public List<(string Url, JsonObject Body)> Received { get; } = [];

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    public void Answer(HttpStatusCode status, int times = 1)
    {
        for (var i = 0; i < times; i++)
        {
            Answers.Enqueue(() => new HttpResponseMessage(status));
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Received.Add((request.RequestUri!.ToString(), JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject()));
        return Answers.TryDequeue(out var answer) ? answer() : new HttpResponseMessage(HttpStatusCode.OK);
    }
}
