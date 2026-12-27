using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Persistence;
using Noetrum.Persistence.Outbox;
using Noetrum.Testing;

namespace Noetrum.IntegrationTests;

/// <summary>What the rest of the system makes of the sample tickets once their events are handled.</summary>
[Collection(OutboxTestGroup.Name)]
public sealed class SampleDataEventsTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sla_automation_and_notifications_handle_every_sample_event()
    {
        postgres.SkipIfUnavailable();
        using var factory = SampleDataTests.WithSampleData(IntegrationFactory.Create(postgres.ConnectionString!));
        using var http = factory.CreateClient();
        var manager = new ApiClient(http, "qa-desk", "itsm-desk-managers");
        var before = await SampleDataTests.WorkItemsAsync(manager);

        var dispatcher = factory.Services.GetRequiredService<OutboxDispatcher>();
        for (var i = 0; i < 1000 && await dispatcher.DispatchBatchAsync(Ct) > 0; i++)
        {
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<OutboxDbContext>();
        Assert.Empty(await outbox.OutboxMessages.AsNoTracking().Where(m => m.ProcessedAt == null).Select(m => $"{m.Type}: {m.LastError}").ToListAsync(Ct));

        // The critical incidents that were resolved each got a review task; nothing else was created.
        var after = await SampleDataTests.WorkItemsAsync(manager);
        var known = before.Select(Number).ToHashSet();
        var created = after.Where(i => !known.Contains(Number(i))).ToList();
        Assert.NotEmpty(created);
        Assert.All(created, i => Assert.StartsWith("Review INC", i!["title"]!.GetValue<string>(), StringComparison.Ordinal));

        // Old tickets were on time or late by their own dates, not by when they were loaded.
        var certificate = after.Single(i => i!["title"]!.GetValue<string>() == "Website certificate has expired")!;
        var sla = await manager.GetJsonAsync<JsonObject>($"/api/v1/work-items/{certificate["id"]}/sla");
        Assert.NotEmpty(sla["timers"]!.AsArray());
        Assert.All(sla["timers"]!.AsArray(), t => Assert.Equal("Met", t!["status"]!.GetValue<string>()));
    }

    private static string Number(JsonNode? item) => item!["number"]!.GetValue<string>();
}
