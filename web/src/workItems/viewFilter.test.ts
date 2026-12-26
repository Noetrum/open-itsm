import { createDefaultEvaluator } from "@noetrum/expressions";
import { describe, expect, it } from "vitest";
import { buildFilter, emptyCriteria, filterToSave, parseFilter, type ViewCriteria } from "./viewFilter";

const me = "0190f000-0000-7000-8000-000000000001";
const evaluator = createDefaultEvaluator();
const matches = (filter: string | undefined, data: Record<string, unknown>) => evaluator.isTruthy(JSON.parse(filter ?? "null"), { data });

describe("buildFilter", () => {
  it("is absent when nothing is narrowed, but a saved view gets a match-all filter", () => {
    expect(buildFilter(emptyCriteria, me)).toBeUndefined();
    expect(matches(filterToSave(emptyCriteria, me), {})).toBe(true);
  });

  it("is one condition alone and an and of several", () => {
    expect(JSON.parse(buildFilter({ ...emptyCriteria, stateCategory: "Active" }, me) ?? "")).toEqual({ "==": [{ var: "stateCategory" }, "Active"] });

    const filter = buildFilter({ ...emptyCriteria, stateCategory: "New", priority: "2", coreType: "incident", assignee: "me" }, me);
    expect(matches(filter, { stateCategory: "New", priority: 2, coreTypeKey: "incident", assigneeId: me })).toBe(true);
    expect(matches(filter, { stateCategory: "New", priority: 3, coreTypeKey: "incident", assigneeId: me })).toBe(false);
    expect(matches(filter, { stateCategory: "New", priority: 2, coreTypeKey: "incident", assigneeId: "someone" })).toBe(false);
  });

  it("matches unassigned items by a null assignee", () => {
    const filter = buildFilter({ ...emptyCriteria, assignee: "unassigned" }, me);
    expect(matches(filter, { assigneeId: null })).toBe(true);
    expect(matches(filter, { assigneeId: me })).toBe(false);
  });

  it("leaves out 'me' until the person is known rather than matching nobody", () => {
    expect(buildFilter({ ...emptyCriteria, assignee: "me" }, undefined)).toBeUndefined();
  });
});

describe("updated", () => {
  it("asks the server for times relative to now", () => {
    expect(JSON.parse(buildFilter({ ...emptyCriteria, updated: "stale7" }, me) ?? "")).toEqual({ "<": [{ var: "updatedAt" }, { ago: [7, "days"] }] });
  });
});

describe("parseFilter", () => {
  const all: ViewCriteria[] = [
    emptyCriteria,
    { ...emptyCriteria, priority: "1" },
    { stateCategory: "Pending", priority: "5", coreType: "change", assignee: "me", updated: "stale3" },
    { ...emptyCriteria, coreType: "service_request", assignee: "unassigned" },
    { ...emptyCriteria, updated: "day" },
  ];

  it.each(all)("reads back what this page saves: %o", (criteria) => {
    expect(parseFilter(filterToSave(criteria, me), me)).toEqual(criteria);
  });

  it.each([
    "{",
    JSON.stringify({ "==": [{ var: "title" }, "x"] }),
    JSON.stringify({ or: [{ "==": [{ var: "priority" }, 1] }] }),
    JSON.stringify({ "!=": [{ var: "priority" }, 1] }),
    JSON.stringify({ "<": [{ var: "updatedAt" }, { ago: [2, "days"] }] }),
    JSON.stringify({ and: [{ "==": [{ var: "priority" }, 1] }, { "==": [{ var: "priority" }, 2] }] }),
    JSON.stringify({ "==": [{ var: "priority" }, 9] }),
    JSON.stringify({ "==": [{ var: "assigneeId" }, "0190f000-0000-7000-8000-000000000099"] }),
  ])("is null for filters the page can't show: %s", (filter) => {
    expect(parseFilter(filter, me)).toBeNull();
  });
});
