import { describe, expect, it } from "vitest";
import { nextSort, readListSearch } from "./listSearch";

describe("readListSearch", () => {
  it("keeps what's usable and drops the rest", () => {
    const filter = '{"==":[{"var":"priority"},1]}';
    expect(readListSearch({ filter, q: "vpn", view: "v1", sort: "-priority" })).toEqual({ filter, q: "vpn", view: "v1", sort: "-priority" });
    expect(readListSearch({ filter: 3, q: "", view: null, sort: "description", other: "x" })).toEqual({});
  });

  it("accepts values the router has already parsed", () => {
    expect(readListSearch({ filter: { "==": [{ var: "priority" }, 1] }, q: 123 })).toEqual({ filter: '{"==":[{"var":"priority"},1]}', q: "123" });
  });
});

it("sorts newest and most urgent first, then the other way round", () => {
  expect(nextSort(undefined, "updatedAt")).toBe("-updatedAt");
  expect(nextSort("-updatedAt", "updatedAt")).toBe("updatedAt");
  expect(nextSort("updatedAt", "updatedAt")).toBe("-updatedAt");
  expect(nextSort("-updatedAt", "priority")).toBe("priority");
  expect(nextSort("priority", "priority")).toBe("-priority");
});
