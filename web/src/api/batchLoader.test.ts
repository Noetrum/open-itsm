import { describe, expect, it, vi } from "vitest";
import { createBatchLoader } from "./batchLoader";

describe("createBatchLoader", () => {
  it("asks once for what's wanted at the same time, in requests of a limited size", async () => {
    const load = vi.fn((ids: readonly string[]) => Promise.resolve(new Map(ids.filter((id) => id !== "x").map((id) => [id, `Name ${id}`]))));
    const get = createBatchLoader(2, load);
    expect(await Promise.all([get("a"), get("b"), get("a"), get("x")])).toEqual(["Name a", "Name b", "Name a", null]);
    expect(load.mock.calls).toEqual([[["a", "b"]], [["x"]]]);

    expect(await get("a")).toBe("Name a");
    expect(load).toHaveBeenCalledTimes(3);
  });

  it("fails only the calls of the request that failed", async () => {
    const get = createBatchLoader(1, (ids) => (ids[0] === "bad" ? Promise.reject(new Error("Refused")) : Promise.resolve(new Map([["good", "Name"]]))));
    const [bad, good] = await Promise.allSettled([get("bad"), get("good")]);
    expect(bad).toMatchObject({ status: "rejected", reason: new Error("Refused") });
    expect(good).toMatchObject({ status: "fulfilled", value: "Name" });
  });
});
