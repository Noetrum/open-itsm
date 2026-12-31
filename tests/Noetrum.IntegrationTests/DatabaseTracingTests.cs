using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Modules.Sla.Data;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace Noetrum.IntegrationTests;

/// <summary>Database queries show up in traces, whichever database is used.</summary>
public sealed class DatabaseTracingTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Queries_are_traced_without_their_values()
    {
        postgres.SkipIfUnavailable();
        const string value = "a-private-value";
        var spans = new SpanRecorder();
        await using var factory = IntegrationFactory.Create(postgres.ConnectionString!)
            .WithServices(services => services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spans)));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<SlaDbContext>().Database;
            var found = await database.SqlQuery<string>($"SELECT {value} AS \"Value\"").ToListAsync(TestContext.Current.CancellationToken);
            Assert.Equal([value], found);
        }

        var texts = spans.Ended.Select(span => string.Join('\n', span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"))).ToList();
        Assert.Contains(texts, text => text.Contains("SELECT", StringComparison.Ordinal));
        Assert.DoesNotContain(texts, text => text.Contains(value, StringComparison.Ordinal));
    }

    private sealed class SpanRecorder : BaseProcessor<Activity>
    {
        public ConcurrentQueue<Activity> Ended { get; } = new();

        public override void OnEnd(Activity data) => Ended.Enqueue(data);
    }
}
