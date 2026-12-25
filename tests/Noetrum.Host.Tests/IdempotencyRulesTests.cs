using System.Text;
using Noetrum.Api.Conventions.Idempotency;

namespace Noetrum.Host.Tests;

public sealed class IdempotencyRulesTests
{
    [Theory]
    [InlineData(200, true)]
    [InlineData(201, true)]
    [InlineData(400, true)]
    [InlineData(404, true)]
    [InlineData(422, true)]
    [InlineData(408, false)]
    [InlineData(409, false)]
    [InlineData(425, false)]
    [InlineData(429, false)]
    [InlineData(500, false)]
    [InlineData(503, false)]
    public void Only_final_outcomes_are_stored(int status, bool stored) =>
        Assert.Equal(stored, IdempotencyMiddleware.IsStorable(status));

    [Fact]
    public void Hash_covers_method_path_query_and_body()
    {
        var body = Encoding.UTF8.GetBytes("""{"title":"a"}""");
        var baseline = IdempotencyMiddleware.ComputeHash("POST", "/api/v1/x", body);

        Assert.Equal(baseline, IdempotencyMiddleware.ComputeHash("post", "/api/v1/x", body));
        Assert.NotEqual(baseline, IdempotencyMiddleware.ComputeHash("PUT", "/api/v1/x", body));
        Assert.NotEqual(baseline, IdempotencyMiddleware.ComputeHash("POST", "/api/v1/y", body));
        Assert.NotEqual(baseline, IdempotencyMiddleware.ComputeHash("POST", "/api/v1/x?dryRun=true", body));
        Assert.NotEqual(baseline, IdempotencyMiddleware.ComputeHash("POST", "/api/v1/x", Encoding.UTF8.GetBytes("""{"title":"b"}""")));
        Assert.Equal(64, baseline.Length);
    }
}
