import { describe, expect, it } from "vitest";
import type { Field } from "@/forms/formRules";
import { builderFields, fromJsonLogic, operatorsFor, toJsonLogic, type ConditionModel } from "./conditionModel";

const severity: Field = {
  key: "severity",
  label: "Severity",
  description: null,
  type: "Choice",
  declaredOn: "security_incident",
  isRequired: false,
  requiredWhen: null,
  options: [],
  referenceTypeKey: null,
  maxLength: null,
  isIndexed: false,
  listKey: "severity",
  choices: [
    { key: "low", label: "Low", isActive: true },
    { key: "high", label: "High", isActive: true },
  ],
};
const flag: Field = { ...severity, key: "vip", label: "VIP", type: "Boolean", listKey: null, choices: [] };
const statuses = [
  { key: "new", label: "New" },
  { key: "waiting", label: "Waiting on customer" },
];
const fields = builderFields([severity, flag], statuses);

describe("builderFields", () => {
  it("offers core fields, supported extension fields and the event", () => {
    const paths = fields.map((f) => f.path);
    expect(paths).toContain("priority");
    expect(paths).toContain("ext.severity");
    expect(paths).toContain("event.toStatus");
    expect(paths).toContain("ext.vip");
    expect(operatorsFor(fields.find((f) => f.path === "ext.vip"))).toEqual(["==", "!="]);
    expect(fields.find((f) => f.path === "status")?.choices).toEqual(statuses);
    expect(fields.find((f) => f.path === "stateCategory")?.choices?.map((c) => c.key)).toEqual(["New", "Active", "Pending", "Resolved", "Closed"]);
  });

  it("offers 'changed' only for fields the event reports by name", () => {
    expect(operatorsFor(fields.find((f) => f.path === "priority"))).toContain("changed");
    expect(operatorsFor(fields.find((f) => f.path === "ext.severity"))).not.toContain("changed");
    expect(operatorsFor(fields.find((f) => f.path === "priority"))).toContain(">=");
    expect(operatorsFor(fields.find((f) => f.path === "title"))).not.toContain(">=");
  });
});

describe("toJsonLogic", () => {
  it("returns null for an empty model (the rule always applies)", () => {
    expect(toJsonLogic({ combinator: "and", rows: [] }, fields)).toBeNull();
  });

  it("emits a single row without a combinator and types number values", () => {
    expect(toJsonLogic({ combinator: "and", rows: [{ path: "priority", operator: "<=", value: "2" }] }, fields)).toEqual({
      "<=": [{ var: "priority" }, 2],
    });
  });

  it("keeps text values as text even when they look numeric", () => {
    expect(toJsonLogic({ combinator: "and", rows: [{ path: "title", operator: "==", value: "42" }] }, fields)).toEqual({
      "==": [{ var: "title" }, "42"],
    });
  });

  it("joins rows and maps the special operators", () => {
    const model: ConditionModel = {
      combinator: "or",
      rows: [
        { path: "title", operator: "contains", value: "outage" },
        { path: "assigneeId", operator: "is_empty", value: "ignored" },
        { path: "ext.severity", operator: "is_not_empty", value: "" },
        { path: "priority", operator: "changed", value: "" },
      ],
    };
    expect(toJsonLogic(model, fields)).toEqual({
      or: [
        { in: ["outage", { var: "title" }] },
        { "!": { var: "assigneeId" } },
        { "!!": { var: "ext.severity" } },
        { in: ["priority", { var: "event.changedFields" }] },
      ],
    });
  });
});

describe("built-in fields and booleans", () => {
  const core = { description: null, parentPath: null, maxLength: null, choices: [], levels: [] };
  const withCore = builderFields([flag], statuses, [
    { ...core, path: "majorIncident", label: "Major incident", kind: "Boolean" },
    { ...core, path: "impact", label: "Impact", kind: "Level", levels: [{ value: 1, label: "High" }] },
  ] as unknown as Parameters<typeof builderFields>[2]);

  it("types booleans and levels, and reads them back", () => {
    const model: ConditionModel = {
      combinator: "and",
      rows: [
        { path: "majorIncident", operator: "==", value: "true" },
        { path: "majorIncident", operator: "changed", value: "" },
        { path: "impact", operator: "<=", value: "1" },
        { path: "ext.vip", operator: "!=", value: "false" },
      ],
    };
    const logic = toJsonLogic(model, withCore);
    expect(logic).toEqual({
      and: [{ "==": [{ var: "majorIncident" }, true] }, { in: ["majorIncident", { var: "event.changedFields" }] }, { "<=": [{ var: "impact" }, 1] }, { "!=": [{ var: "ext.vip" }, false] }],
    });
    expect(fromJsonLogic(logic, withCore)).toEqual(model);
  });

  it("leaves a boolean on another kind of field, and an empty test on a boolean, as JSON", () => {
    expect(fromJsonLogic({ "==": [{ var: "title" }, true] }, withCore)).toBeUndefined();
    expect(fromJsonLogic({ "!": { var: "majorIncident" } }, withCore)).toBeUndefined();
  });
});

describe("fromJsonLogic", () => {
  it("reads no condition as an empty model", () => {
    expect(fromJsonLogic(null)).toEqual({ combinator: "and", rows: [] });
  });

  it("round-trips everything the builder writes", () => {
    const model: ConditionModel = {
      combinator: "and",
      rows: [
        { path: "priority", operator: ">=", value: "3" },
        { path: "event.toStatus", operator: "==", value: "waiting" },
        { path: "title", operator: "contains", value: "VPN" },
        { path: "assigneeId", operator: "is_empty", value: "" },
        { path: "description", operator: "is_not_empty", value: "" },
        { path: "status", operator: "changed", value: "" },
      ],
    };
    expect(fromJsonLogic(toJsonLogic(model, fields))).toEqual(model);
  });

  it("accepts the array form of unary operators", () => {
    expect(fromJsonLogic({ "!": [{ var: "assigneeId" }] })).toEqual({ combinator: "and", rows: [{ path: "assigneeId", operator: "is_empty", value: "" }] });
  });

  it.each([
    ["nesting", { and: [{ or: [{ "==": [{ var: "a" }, 1] }] }] }],
    ["an unsupported operator", { some: [{ var: "items" }, { "==": [{ var: "" }, 1] }] }],
    ["a computed comparison", { "==": [{ var: "a" }, { var: "b" }] }],
    ["an empty combinator", { and: [] }],
    ["a three-argument between", { "<": [1, { var: "priority" }, 3] }],
    ["a non-object", true],
  ])("refuses %s (it stays as JSON)", (_, condition) => {
    expect(fromJsonLogic(condition)).toBeUndefined();
  });
});
