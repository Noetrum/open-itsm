using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>Sends requests as a named test user. Groups map to roles in <see cref="NoetrumFactory"/>.</summary>
internal sealed class ApiClient(HttpClient http, string subject, string? groups = null, string? claims = null)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public Task<HttpResponseMessage> GetAsync(string url) => SendAsync(HttpMethod.Get, url, null);

    public Task<HttpResponseMessage> PostAsync(string url, object body) => SendAsync(HttpMethod.Post, url, body);

    public Task<HttpResponseMessage> PostAsync(string url, object body, string idempotencyKey) =>
        SendAsync(HttpMethod.Post, url, body, idempotencyKey);

    public Task<HttpResponseMessage> PutAsync(string url, object? body = null) => SendAsync(HttpMethod.Put, url, body);

    public Task<HttpResponseMessage> DeleteAsync(string url) => SendAsync(HttpMethod.Delete, url, null);

    /// <summary>A request with an <c>If-Match</c> header (optimistic concurrency).</summary>
    public Task<HttpResponseMessage> SendIfMatchAsync(HttpMethod method, string url, object? body, string ifMatch)
    {
        var request = TestRequests.Get(url, subject, groups, claims);
        request.Method = method;
        request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: Json);
        }

        return http.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>The caller's person id; signing in for the first time provisions the person.</summary>
    public async Task<Guid> PersonIdAsync() => (await GetJsonAsync<System.Text.Json.Nodes.JsonObject>("/api/v1/people/me"))["id"]!.GetValue<Guid>();

    /// <summary>A JSON request with extra headers, e.g. If-None-Match.</summary>
    public Task<HttpResponseMessage> SendHeadersAsync(HttpMethod method, string url, object? body, params (string Name, string Value)[] headers)
    {
        var request = TestRequests.Get(url, subject, groups, claims);
        request.Method = method;
        foreach (var (name, value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: Json);
        }

        return http.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>JSON Merge Patch (<c>application/merge-patch+json</c>) with an optional If-Match header.</summary>
    public Task<HttpResponseMessage> PatchAsync(string url, string mergePatch, string? ifMatch)
    {
        var request = TestRequests.Get(url, subject, groups, claims);
        request.Method = HttpMethod.Patch;
        request.Content = new StringContent(mergePatch, System.Text.Encoding.UTF8, "application/merge-patch+json");
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return http.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>Sends a file as the request body.</summary>
    public Task<HttpResponseMessage> UploadAsync(string url, byte[] content)
    {
        var request = TestRequests.Get(url, subject, groups, claims);
        request.Method = HttpMethod.Post;
        request.Content = new ByteArrayContent(content) { Headers = { ContentType = new("application/octet-stream") } };
        return http.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public async Task<T> GetJsonAsync<T>(string url)
    {
        var response = await GetAsync(url);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(Json, TestContext.Current.CancellationToken))!;
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body, string? idempotencyKey = null)
    {
        var request = TestRequests.Get(url, subject, groups, claims);
        request.Method = method;
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: Json);
        }

        return http.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
