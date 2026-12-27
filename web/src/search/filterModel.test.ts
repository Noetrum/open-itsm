import { describe, expect, it } from "vitest";
import type { Schemas } from "@/api/client";
import { condition, fromFilter, group, incompleteCondition, toFilter, withOperator } from "./filterModel";

const type = (key: string, parentKey: string | null, isCore: boolean): Schemas["TypeSummaryDto"] => ({ key, name: key, description: null, family: "WorkItem", parentKey, isAbstract: false, isCore });
const types = [type("incident", null, true), type("change", null, true), type("outage", "incident", false), type("security", "incident", false), type("phishing", "security", false)];

const v = (path: string) => ({ var: path });
const isIncident = { "==": [v("coreTypeKey"), "incident"] };

describe("search filters", () => {
  it.each([
    ["everything", true],
    ["a whole type", isIncident],
    ["a derived type", { "==": [v("typeKey"), "outage"] }],
    ["a type with derived types", { and: [{ in: [v("typeKey"), ["security", "phishing"]] }, { "==": [v("priority"), 1] }] }],
    ["one condition", { contains: [v("title"), "vpn"] }],
    ["nested groups", { and: [isIncident, { or: [{ "==": [v("priority"), 1] }, { and: [{ in: [v("category"), ["a", "b"]] }, { "!": { contains: [v("ext.site"), "HQ"] } }] }] }] }],
    ["an or at the top", { or: [{ "==": [v("status"), "new"] }, { "==": [v("assigneeId"), null] }] }],
    ["not any of", { "!": { in: [v("priority"), [4, 5]] } }],
    ["lists that include any of", { or: [{ in: ["emea", v("ext.regions")] }, { in: ["apac", v("ext.regions")] }] }],
    ["lists that include none of", { "!": { or: [{ in: ["emea", v("ext.regions")] }, { in: ["apac", v("ext.regions")] }] } }],
    ["relative times", { and: [{ ">=": [v("createdAt"), { ago: [2, "weeks"] }] }, { "<": [v("updatedAt"), { ago: [3, "days"] }] }, { "<=": [{ ago: [0, "minutes"] }, v("dueAt"), { fromNow: [4, "hours"] }] }] }],
    ["not empty", { "!=": [v("resolvedAt"), null] }],
    ["what it has no controls for", { and: [{ "!": { and: [{ var: "majorIncident" }, { ">": [1, 2] }] } }, { "==": [v("typeKey"), "security"] }, { in: [v("category"), []] }] }],
    ["an or of different fields that looks like a list", { or: [{ in: ["a", v("ext.x")] }, { in: ["b", v("ext.y")] }] }],
  ])("reads back %s unchanged", (_, filter) => {
    expect(toFilter(fromFilter(filter, types), types)).toEqual(filter);
  });

  it("splits the type from the conditions", () => {
    const model = fromFilter({ and: [isIncident, { or: [{ "==": [v("priority"), 1] }, { "==": [v("priority"), 2] }] }] }, types);
    expect(model.typeKey).toBe("incident");
    expect(model.root.combinator).toBe("or");
    expect(model.root.children).toHaveLength(2);
  });

  it("ignores empty groups and unfinished conditions, and can say which is unfinished", () => {
    const root = group("and", [group("or"), condition("title", "contains"), condition("priority", "in", [1])]);
    expect(toFilter({ typeKey: "", root }, types)).toEqual({ in: [v("priority"), [1]] });
    expect(incompleteCondition(root)?.path).toBe("title");
  });

  it("keeps a value when the new operator can use it", () => {
    const is = condition("priority", "==", 2);
    expect(withOperator(is, "in").value).toEqual([2]);
    expect(withOperator(withOperator(is, "in"), "!=").value).toBe(2);
    expect(withOperator(is, "empty").value).toBeUndefined();
    expect(withOperator(condition("dueAt", "last", { amount: 3, unit: "days" }), "<").value).toBeUndefined();
  });
});
