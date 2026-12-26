import { describe, expect, it } from "vitest";
import { pageChecks } from "@/routes/pages";

describe("lazily loaded pages", () => {
  it("all load with the export they name", async () => {
    expect(pageChecks.length).toBeGreaterThan(40);
    // A wrong module or export name fails here rather than when someone first opens the page.
    await Promise.all(pageChecks.map((check) => check()));
  }, 30_000);
});
