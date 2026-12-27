# Noetrum.Client

A typed C# client for the Noetrum ITSM API, generated with [Kiota](https://learn.microsoft.com/openapi/kiota/) from the
API's OpenAPI document. Requires .NET 10.

```csharp
using Noetrum.Client;
using Noetrum.Client.Models;

var noetrum = NoetrumClientFactory.Create(new Uri("https://itsm.example.com"), apiKey);

var ticket = await noetrum.Api.V1.WorkItems.PostAsync(
    new CreateWorkItemRequest { TypeKey = "incident", Title = "Disk almost full on srv-files-01", Priority = 2 },
    request => request.IdempotencyKey(alertId));
```

The builders follow the API's paths: `/api/v1/cmdb/items/{id}` is `noetrum.Api.V1.Cmdb.Items[id]`.

## Changing records

Changes need the version you read, so nobody's edit is lost. An `EntityTag` carries it:

```csharp
var item = noetrum.Api.V1.WorkItems[ticket.Id!.Value];
var tag = new EntityTag();
await item.GetAsync(tag.Read);
await item.PatchAsync(new JsonObject { ["status"] = "in_progress", ["description"] = null }, tag.IfMatch);
```

In a merge patch, `null` clears a field and a field you leave out stays as it is. Extension fields are a `JsonObject`
too: `ticket.Ext?["asset_tag"]`.

## Errors

- `HttpValidationProblemDetails` (400): the values were refused; `FieldErrors` says which and why.
- `ProblemDetails`: anything else, with `ResponseStatusCode` and `Message`. 412 means the record changed since you read it.

Requests refused with 429 are sent again after the server's `Retry-After`: twice by default, waiting at most 30
seconds. Nothing else is retried. Give POSTs an idempotency key if you retry them yourself.

## Tokens and HttpClient

`NoetrumClientOptions.Token` is called for every request, so it can return a fresh OAuth access token. The token is only
sent to `BaseUrl`. To use `IHttpClientFactory`, create the `HttpClient` with the handlers from
`NoetrumClientFactory.CreateHandlers(options)` and pass it to `Create(options, httpClient)`.

GPL-3.0-only.
