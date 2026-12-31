import { afterEach, describe, expect, it, vi } from "vitest";

vi.mock("@/auth/userManager", () => ({ getAccessToken: () => Promise.resolve("token") }));

describe("api requests", () => {
  afterEach(() => vi.unstubAllGlobals());

  it("say which time zone the person is in, so days in a search are theirs", async () => {
    const sent = vi.fn<(request: Request) => Promise<Response>>(() => Promise.resolve(Response.json({ items: [] })));
    vi.stubGlobal("fetch", sent);
    const { api } = await import("./client");
    await api.GET("/api/v1/work-items", { baseUrl: "http://localhost", params: { query: { q: "created:today" } } });
    const headers = sent.mock.calls[0][0].headers;
    expect(headers.get("X-Time-Zone")).toBe(new Intl.DateTimeFormat().resolvedOptions().timeZone);
    expect(headers.get("Authorization")).toBe("Bearer token");
  });
});
