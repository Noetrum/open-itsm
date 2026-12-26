import { describe, expect, it, vi } from "vitest";
import { loadConfig, parseConfig } from "./config";

const valid = {
  oidcAuthority: "https://idp.example.com/realms/noetrum",
  oidcClientId: "noetrum-web",
  docsBaseUrl: "https://docs.example.com/admin/",
};

describe("parseConfig", () => {
  it("accepts the documented shape", () => {
    expect(parseConfig({ ...valid, extra: true })).toEqual(valid);
  });

  it.each([
    ["not an object", "nope"],
    ["null", null],
    ["missing authority", { oidcClientId: "x" }],
    ["relative authority", { ...valid, oidcAuthority: "/realms/noetrum" }],
    ["javascript: authority", { ...valid, oidcAuthority: "javascript:alert(1)" }],
    ["blank client id", { ...valid, oidcClientId: "  " }],
    ["missing docs URL", { oidcAuthority: valid.oidcAuthority, oidcClientId: valid.oidcClientId }],
    ["javascript: docs URL", { ...valid, docsBaseUrl: "javascript:alert(1)" }],
  ])("rejects %s", (_name, value) => {
    expect(() => parseConfig(value)).toThrow();
  });
});

describe("loadConfig", () => {
  it("fetches /app-config.json without caching", async () => {
    const fetchImpl = vi.fn<typeof fetch>().mockResolvedValue(Response.json(valid));

    await expect(loadConfig(fetchImpl)).resolves.toEqual(valid);
    expect(fetchImpl).toHaveBeenCalledWith("/app-config.json", expect.objectContaining({ cache: "no-store" }));
  });

  it("fails on an error response", async () => {
    const fetchImpl = vi.fn<typeof fetch>().mockResolvedValue(new Response("", { status: 404 }));

    await expect(loadConfig(fetchImpl)).rejects.toThrow("HTTP 404");
  });
});
