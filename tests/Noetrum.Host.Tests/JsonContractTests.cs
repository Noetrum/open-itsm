using System.Net;
using System.Text;
using Noetrum.Testing;

namespace Noetrum.Host.Tests;

/// <summary>Request bodies must match the documented JSON types exactly.</summary>
public sealed class JsonContractTests(NoetrumFactory factory) : IClassFixture<NoetrumFactory>
{
    [Fact]
    public async Task Numbers_sent_as_strings_are_rejected()
    {
        using var client = factory.CreateClient();
        var request = TestRequests.Get("/api/v1/work-items", "alice");
        request.Method = HttpMethod.Post;
        request.Content = new StringContent("""{"typeKey":"incident","title":"x","priority":"3"}""", Encoding.UTF8, "application/json");

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("""{"typeKey":"incident","title":"x","title":"y"}""")]
    [InlineData("""{"typeKey":"incident","title":"x","ext":{"site":"a","site":"b"}}""")]
    [InlineData("""{"typeKey":"incident","title":"x","ext":{"site":"a","Site":"b"}}""")]
    [InlineData("""{"typeKey":"incident","title":"x","ext":{"place":{"site":"a","site":"b"}}}""")]
    public async Task A_property_named_twice_is_a_bad_request(string body)
    {
        using var client = factory.CreateClient();
        var request = TestRequests.Get("/api/v1/work-items", "alice");
        request.Method = HttpMethod.Post;
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(request, TestContext.Current.CancellationToken)).StatusCode);
    }
}
