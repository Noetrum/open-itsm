using System.Net;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

public sealed class WorkItemExportTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly PostgresFixture _postgres;
    private readonly NoetrumFactory? _factory;
    private readonly HttpClient? _http;

    public WorkItemExportTests(PostgresFixture postgres)
    {
        _postgres = postgres;
        if (postgres.ConnectionString is null)
        {
            return;
        }

        _factory = IntegrationFactory.Create(postgres.ConnectionString);
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http?.Dispose();
        _factory?.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Exports_only_readable_matching_items_as_safe_csv()
    {
        _postgres.SkipIfUnavailable();
        var tag = Guid.NewGuid().ToString("N")[..10];
        var requester = new ApiClient(_http!, $"exp-{tag}");
        var other = new ApiClient(_http!, $"exp-other-{tag}");
        Assert.Equal(HttpStatusCode.Created, (await requester.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = $"=HYPERLINK(\"x\") {tag}" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await requester.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = $"Plain, {tag}" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await other.PostAsync("/api/v1/work-items", new { typeKey = "incident", title = $"Someone else's {tag}" })).StatusCode);

        var response = await requester.GetAsync($"/api/v1/work-items/export?q={tag}");
        var csv = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        var lines = csv.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("Number,Type,Title", lines[0], StringComparison.Ordinal);
        Assert.Contains(lines, l => l.Contains($"\"'=HYPERLINK(\"\"x\"\") {tag}\"", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains($"\"Plain, {tag}\"", StringComparison.Ordinal));
        Assert.DoesNotContain("Someone else", csv, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.BadRequest, (await requester.GetAsync("/api/v1/work-items/export?filter=%7Bbad")).StatusCode);
    }
}
