using System.Net;
using System.Net.Http.Json;
using Noetrum.Client;
using Noetrum.Client.Models;
using Noetrum.Testing;
using CreatedKey = Noetrum.Modules.Integrations.CreatedApiKeyDto;

namespace Noetrum.IntegrationTests;

/// <summary>The C# client against the real API, signed in with an API key as an integration would be.</summary>
public sealed class ClientSdkTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly string[] Permissions = ["workitems.create", "workitems.read", "workitems.update"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Creates_reads_and_changes_a_ticket()
    {
        postgres.SkipIfUnavailable();
        using var factory = IntegrationFactory.Create(postgres.ConnectionString!);
        using var plain = factory.CreateClient();
        var root = new ApiClient(plain, IntegrationFactory.RootSubject);
        var clientId = $"client-{Guid.NewGuid():N}";
        await IntegrationClientSetup.RegisterAsync(root, clientId, Permissions);
        Assert.Equal(HttpStatusCode.Created, (await root.PostAsync("/api/v1/integrations/allowed-networks", new { clientId, network = "127.0.0.1/32" })).StatusCode);
        var issued = await root.PostAsync($"/api/v1/integrations/clients/{clientId}/api-keys", new { name = "SDK", expiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        var key = (await issued.Content.ReadFromJsonAsync<CreatedKey>(ApiClient.Json, Ct))!.Key;

        var options = new NoetrumClientOptions { BaseUrl = factory.ClientOptions.BaseAddress, Token = _ => ValueTask.FromResult(key) };
        using var http = factory.CreateDefaultClient([.. NoetrumClientFactory.CreateHandlers(options)]);
        var items = NoetrumClientFactory.Create(options, http).Api.V1.WorkItems;

        var request = new CreateWorkItemRequest { TypeKey = "incident", Title = "Printer is on fire", Priority = 2 };
        var created = await items.PostAsync(request, r => r.IdempotencyKey("sdk-1"), Ct);
        var again = await items.PostAsync(request, r => r.IdempotencyKey("sdk-1"), Ct);
        Assert.Equal(created!.Id, again!.Id);

        var item = items[created.Id!.Value];
        var tag = new EntityTag();
        Assert.Equal(("Printer is on fire", StateCategory.New), ((await item.GetAsync(tag.Read, Ct))!.Title, (await item.GetAsync(cancellationToken: Ct))!.StateCategory));
        var stale = new EntityTag();
        await item.GetAsync(stale.Read, Ct);

        Assert.Equal(1, (await item.PatchAsync(new JsonObject { ["priority"] = 1 }, tag.IfMatch, Ct))!.Priority);
        Assert.Equal("Still burning", (await item.PatchAsync(new JsonObject { ["description"] = "Still burning" }, tag.IfMatch, Ct))!.Description);
        Assert.Null((await item.PatchAsync(new JsonObject { ["description"] = null }, tag.IfMatch, Ct))!.Description);

        var changed = await Assert.ThrowsAsync<ProblemDetails>(() => item.PatchAsync(new JsonObject { ["priority"] = 3 }, stale.IfMatch, Ct));
        Assert.Equal(412, changed.ResponseStatusCode);
        Assert.NotEmpty(changed.Message);
        var invalid = await Assert.ThrowsAsync<HttpValidationProblemDetails>(() => item.PatchAsync(new JsonObject { ["priority"] = 99 }, tag.IfMatch, Ct));
        Assert.NotEmpty(invalid.Message);
        Assert.NotEmpty(invalid.FieldErrors["priority"]);

        var page = await items.GetAsync(r => r.QueryParameters.Limit = 10, Ct);
        Assert.Contains(page!.Items!, i => i.Id == created.Id);
    }
}
