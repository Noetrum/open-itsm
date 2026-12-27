# @noetrum/client

A typed TypeScript client for the Noetrum ITSM API, generated from `api/openapi.v1.json`. Every path,
parameter and body is checked at compile time.

```ts
import { createNoetrumClient, ifMatch, unwrap, withETag } from "@noetrum/client";

const noetrum = createNoetrumClient({ baseUrl: "https://itsm.example.com", token: () => process.env.NOETRUM_API_KEY });

const { data: item, etag } = withETag(await noetrum.GET("/api/v1/cmdb/items/{id}", { params: { path: { id } } }));
if (etag) {
  const changed = { name: "web-01", description: item.description, status: item.status, ownerGroupId: item.ownerGroup?.id ?? null, ext: item.ext };
  unwrap(await noetrum.PUT("/api/v1/cmdb/items/{id}", { params: { path: { id }, header: ifMatch(etag) }, body: changed }));
}
```

- `token` is an API key (`nk_...`) or an OAuth access token, or a function returning one per request.
- Requests refused with 429 are sent again after `Retry-After` (twice by default, waiting at most 30 seconds).
- `unwrap` throws `NoetrumApiError` with the problem details (`status`, `detail`, field `errors`).

Released together with the C# client, under the same version (see CONTRIBUTING.md). In this repository, `pnpm generate:api` (in `web/`) regenerates its schema
along with the web app's, and a test fails if they drift apart.
