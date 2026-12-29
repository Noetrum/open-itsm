import { describe, expect, it } from "vitest";
import { combineFilters, nextSort, readListSearch } from "./listSearch";

describe("readListSearch", () => {
  it("keeps what's usable and drops the rest", () => {
    const filter = '{"==":[{"var":"priority"},1]}';
    expect(readListSearch({ filter, q: "vpn", view: "v1", sort: "-priority", group: "status" })).toEqual({ filter, q: "vpn", view: "v1", sort: "-priority", group: "status" });
    expect(readListSearch({ filter: 3, q: "", view: null, sort: "description", group: "title", other: "x" })).toEqual({});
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

it("combines a group's filter with the list's", () => {
  const group = '{"==":[{"var":"assigneeId"},null]}';
  expect(combineFilters(undefined, group)).toBe(group);
  expect(JSON.parse(combineFilters("true", group))).toEqual({ and: [true, { "==": [{ var: "assigneeId" }, null] }] });
});
