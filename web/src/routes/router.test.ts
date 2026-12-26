import { describe, expect, it } from "vitest";
import * as pages from "@/routes/pages";

describe("lazily loaded pages", () => {
  it("all load", async () => {
    const all = Object.values(pages);
    expect(all.length).toBeGreaterThan(40);
    // A wrong module or export name fails here rather than when someone first opens the page.
    await Promise.all(
      all.map((page) => {
        if (!page.preload) throw new Error("Expected a lazily loaded page.");
        return page.preload();
      }),
    );
  }, 30_000);
});
