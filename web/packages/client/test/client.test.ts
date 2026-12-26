import { describe, expect, it } from "vitest";
import { createNoetrumClient, type Schemas, ifMatch, NoetrumApiError, retryAfterMs, unwrap, withETag } from "../src/index";

const id = "0194f5a0-0000-7000-8000-000000000001";

function fakeFetch(responses: Response[]) {
  const requests: Request[] = [];
  const fetch = async (request: Request) => {
    requests.push(request);
    const next = responses.shift();
    if (!next) throw new Error("Unexpected request");
    return next;
  };
  return { fetch: fetch as typeof globalThis.fetch, requests };
}

const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json", ...headers } });

describe("createNoetrumClient", () => {
  it("sends the token as a bearer and reads typed data with its ETag", async () => {
    const { fetch, requests } = fakeFetch([json({ id, title: "Printer" }, 200, { ETag: '"42"' })]);
    const client = createNoetrumClient({ baseUrl: "https://itsm.example/", token: () => "nk_abc_secret", fetch });
    const { data, etag } = withETag(await client.GET("/api/v1/work-items/{id}", { params: { path: { id } } }));
    expect(data.title).toBe("Printer");
    expect(etag).toBe('"42"');
    expect(requests[0].url).toBe(`https://itsm.example/api/v1/work-items/${id}`);
    expect(requests[0].headers.get("Authorization")).toBe("Bearer nk_abc_secret");
  });

  it("retries a rate-limited request after Retry-After, body and all", async () => {
    const slept: number[] = [];
    const { fetch, requests } = fakeFetch([new Response(null, { status: 429, headers: { "Retry-After": "2" } }), json({ id }, 201)]);
    const client = createNoetrumClient({ baseUrl: "https://itsm.example", token: "t", fetch, sleep: async (ms) => void slept.push(ms) });
    const created = await client.POST("/api/v1/work-items", {
      // A partial body (the other fields are nullable): the test only checks it is sent again.
      body: { typeKey: "incident", title: "Down" } as Schemas["CreateWorkItemRequest"],
      params: { header: { "Idempotency-Key": "k1" } },
    });
    expect(created.response.status).toBe(201);
    expect(slept).toEqual([2000]);
    expect(requests).toHaveLength(2);
    expect(await requests[1].json()).toMatchObject({ title: "Down" });
  });

  it("gives up when the server asks for too long a wait, or after the retries", async () => {
    const long = fakeFetch([new Response(null, { status: 429, headers: { "Retry-After": "120" } })]);
    const client = createNoetrumClient({ baseUrl: "https://itsm.example", token: "t", fetch: long.fetch, sleep: async () => {} });
    expect((await client.GET("/api/v1/me")).response.status).toBe(429);
    expect(long.requests).toHaveLength(1);

    const busy = fakeFetch([0, 1, 2].map(() => new Response(null, { status: 429 })));
    const again = createNoetrumClient({ baseUrl: "https://itsm.example", token: "t", fetch: busy.fetch, sleep: async () => {} });
    expect((await again.GET("/api/v1/me")).response.status).toBe(429);
    expect(busy.requests).toHaveLength(3);
  });

  it("sends If-Match and throws problems as errors", async () => {
    const { fetch, requests } = fakeFetch([json({ title: "Precondition Failed", status: 412, detail: "It changed since you read it." }, 412)]);
    const client = createNoetrumClient({ baseUrl: "https://itsm.example", token: "t", fetch });
    const result = await client.PUT("/api/v1/cmdb/items/{id}", { params: { path: { id }, header: ifMatch('"7"') }, body: { name: "web-01", description: null, status: null, ownerGroupId: null, ext: null } });
    expect(requests[0].headers.get("If-Match")).toBe('"7"');
    expect(() => unwrap(result)).toThrow(NoetrumApiError);
    expect(() => unwrap(result)).toThrow("It changed since you read it.");
  });
});

describe("retryAfterMs", () => {
  it("reads seconds and HTTP dates", () => {
    const now = Date.parse("2026-12-26T12:00:00Z");
    expect(retryAfterMs("5", now)).toBe(5000);
    expect(retryAfterMs("Sat, 26 Dec 2026 12:00:10 GMT", now)).toBe(10_000);
    expect(retryAfterMs("Sat, 26 Dec 2026 11:00:00 GMT", now)).toBe(0);
    expect(retryAfterMs(null, now)).toBeUndefined();
    expect(retryAfterMs("soon", now)).toBeUndefined();
  });
});

describe("schema", () => {
  it("is generated from the same OpenAPI document as the web app's", async () => {
    const { readFile } = await import("node:fs/promises");
    const mine = await readFile(new URL("../src/schema.d.ts", import.meta.url), "utf8");
    const web = await readFile(new URL("../../../src/api/schema.d.ts", import.meta.url), "utf8");
    // Run `pnpm generate:api` in web/ after changing the API.
    expect(mine === web).toBe(true);
  });
});
