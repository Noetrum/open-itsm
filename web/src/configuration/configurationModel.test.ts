import { describe, expect, it } from "vitest";
import type { FieldDefinition, TypeSummary } from "@/api/configuration";
import { valueKeyFromLabel } from "./keys";
import { buildList, move, newRow, toRows, type ValueRow } from "./listModel";
import { noTexts } from "./translations";
import { buildField, recordConditionFields, toFieldInput, typeTree, type FieldInputValues } from "./typeModel";

const row = (id: number, change: Partial<ValueRow>): ValueRow => ({ ...newRow([]), id, ...change });

describe("valueKeyFromLabel", () => {
  it.each([
    ["In progress", "in_progress"],
    ["24x7 support", "24x7_support"],
    ["Résumé", "resume"],
    ["  (none)  ", "none"],
    ["!!", ""],
  ])("%s becomes %s", (label, key) => expect(valueKeyFromLabel(label)).toBe(key));
});

describe("buildList", () => {
  const input = { name: "Sites", description: "", isStatusList: false, isTranslatable: true };

  it("sends values in order, with keys made from labels unless typed", () => {
    const rows = [row(0, { label: "Head office" }), row(1, { label: "Depot", key: "d-1", keyFixed: true, isActive: false })];
    expect(buildList({ ...input, rows })).toEqual({
      list: {
        name: "Sites",
        description: null,
        items: [
          { key: "head_office", label: "Head office", sortOrder: null, isActive: true, stateCategory: null, parentKey: null, translations: {} },
          { key: "d-1", label: "Depot", sortOrder: null, isActive: false, stateCategory: null, parentKey: null, translations: {} },
        ],
      },
    });
  });

  it("names each value at fault", () => {
    const rows = [row(0, { label: "A" }), row(1, { label: "a" }), row(2, {}), row(3, { label: "B", key: "Not ok", keyFixed: true })];
    expect(buildList({ ...input, name: " ", rows })).toEqual({
      errors: {
        name: "Enter a name.",
        "items[1].label": "Another value has this label.",
        "items[1].key": "Another value has this key.",
        "items[2].label": "Enter a label.",
        "items[3].key": expect.stringContaining("lowercase") as string,
      },
    });
    expect(buildList({ ...input, rows: [] })).toEqual({ errors: { items: "Add at least one value." } });
  });

  it("allows the same label under different parents", () => {
    const rows = [row(0, { label: "Other", key: "other_hw", keyFixed: true, parentKey: "hw" }), row(1, { label: "Other", key: "other_sw", keyFixed: true, parentKey: "sw" })];
    expect(buildList({ ...input, rows })).toHaveProperty("list");
  });

  it("needs a state for every status, and drops states when the list isn't one of statuses", () => {
    const rows = [row(0, { label: "Open", stateCategory: "New" }), row(1, { label: "Done" })];
    expect(buildList({ ...input, isStatusList: true, rows })).toEqual({ errors: { "items[1].stateCategory": "Choose a state." } });
    expect(buildList({ ...input, rows })).toMatchObject({ list: { items: [{ stateCategory: null }, { stateCategory: null }] } });
  });

  it("round-trips a saved list, keeping parents it doesn't show", () => {
    const values = [{ key: "vpn", label: "VPN", sortOrder: 10, isActive: true, stateCategory: null, parentKey: "network" }];
    const rows = toRows({ key: "sub", name: "Sub", description: null, isCore: false, usedBy: [], parentListKey: null, values });
    expect(rows[0]).toMatchObject({ saved: true, keyFixed: true });
    expect(buildList({ ...input, rows })).toMatchObject({ list: { items: [{ key: "vpn", parentKey: "network" }] } });
  });

  it("moves values", () => expect(move(["a", "b", "c"], 2, -1)).toEqual(["a", "c", "b"]));
});

const type = (key: string, name: string, parentKey: string | null, family: TypeSummary["family"] = "WorkItem"): TypeSummary => ({
  key, name, parentKey, family, description: null, isAbstract: false, isCore: false,
});

describe("typeTree", () => {
  it("lists each type before the ones derived from it, by name", () => {
    const types = [type("vip", "VIP incident", "incident"), type("task", "Task", "work_item"), type("incident", "Incident", "work_item"), type("work_item", "Work item", null), type("ci", "CI", null, "ConfigurationItem")];
    expect(typeTree(types, "WorkItem").map((r) => [r.type.key, r.depth])).toEqual([["work_item", 0], ["incident", 1], ["vip", 2], ["task", 1]]);
  });
});

describe("buildField", () => {
  const input: FieldInputValues = {
    key: "site", label: "Site", type: "Text", description: "", requirement: "never", requiredWhen: null, conditionValid: true, listKey: "", options: "", referenceTypeKey: "", maxLength: "", isIndexed: false, sortOrder: "0", translations: noTexts,
  };

  it("sends only what suits the type of field", () => {
    const leftovers = { options: "a\nb", listKey: "sites", referenceTypeKey: "server", maxLength: "50" };
    expect(buildField({ ...input, ...leftovers })).toMatchObject({ request: { maxLength: 50, options: null, listKey: null, referenceTypeKey: null } });
    expect(buildField({ ...input, ...leftovers, type: "Choice" })).toMatchObject({ request: { maxLength: null, options: null, listKey: "sites", referenceTypeKey: null } });
    expect(buildField({ ...input, ...leftovers, listKey: "", type: "MultiChoice" })).toMatchObject({ request: { options: ["a", "b"], listKey: null } });
    expect(buildField({ ...input, ...leftovers, type: "Reference" })).toMatchObject({ request: { options: null, listKey: null, referenceTypeKey: "server" } });
  });

  it("says what's missing", () => {
    expect(buildField({ ...input, label: "", key: "", type: "Choice", sortOrder: "x" })).toMatchObject({ errors: { label: "Enter a label.", key: expect.anything() as unknown, options: "Enter at least one option.", sortOrder: expect.anything() as unknown } });
    expect(buildField({ ...input, type: "Reference" })).toEqual({ errors: { referenceTypeKey: "Choose a type." } });
    expect(buildField({ ...input, maxLength: "0" })).toHaveProperty("errors.maxLength");
  });

  it("requires a condition only for fields required when it holds", () => {
    const requiredWhen = { "==": [{ var: "priority" }, 1] };
    expect(buildField({ ...input, requirement: "when" })).toHaveProperty("errors.requiredWhen");
    expect(buildField({ ...input, requirement: "when", requiredWhen, conditionValid: false })).toHaveProperty("errors.requiredWhen");
    expect(buildField({ ...input, requirement: "when", requiredWhen })).toMatchObject({ request: { isRequired: false, requiredWhen } });
    expect(buildField({ ...input, requirement: "always", requiredWhen })).toMatchObject({ request: { isRequired: true, requiredWhen: null } });
  });
});

describe("buildField for a saved field", () => {
  const saved: FieldDefinition = {
    key: "note", typeKey: "incident", label: "Note", type: "Text", description: null, isRequired: false, requiredWhen: null, options: [], listKey: null, referenceTypeKey: null, maxLength: 600, isIndexed: false, sortOrder: 0,
  };

  it("lets the longest text grow but not shrink, counting the usual limit", () => {
    const input = toFieldInput(saved);
    expect(buildField(input, saved)).toMatchObject({ request: { maxLength: 600 } });
    expect(buildField({ ...input, maxLength: "601" }, saved)).toHaveProperty("request");
    expect(buildField({ ...input, maxLength: "599" }, saved)).toHaveProperty("errors.maxLength");
    // Without its own limit a text field takes 500 characters, fewer than this one does now.
    expect(buildField({ ...input, maxLength: "" }, saved)).toHaveProperty("errors.maxLength");
    expect(buildField({ ...input, maxLength: "" }, { ...saved, maxLength: 50 })).toHaveProperty("request");
  });
});

describe("recordConditionFields", () => {
  it("offers what the family's records have, without automation's event", () => {
    const paths = (family: TypeSummary["family"]) => recordConditionFields({ family, fields: [], coreFields: [], lifecycle: null }).map((f) => f.path);
    expect(paths("WorkItem")).toContain("title");
    expect(paths("WorkItem").some((p) => p.startsWith("event."))).toBe(false);
    expect(paths("ConfigurationItem")).toEqual(["name", "description", "status", "ownerGroupId"]);
    expect(paths("Record")).toEqual([]);
  });
});
