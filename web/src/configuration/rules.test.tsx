import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { ResolvedType } from "@/api/client";
import { renderWithRouter } from "@/test/renderWithRouter";
import { buildRule, describeRule, sampleRecord, setFieldsDialect, toRuleInput, type Rule } from "./ruleModel";
import { RulesSection } from "./RulesSection";

const field = (key: string, label: string, type: ResolvedType["fields"][number]["type"], options: string[] = []): ResolvedType["fields"][number] => ({
  key, label, type, options, description: null, declaredOn: "incident", isRequired: false, requiredWhen: null, referenceTypeKey: null, maxLength: null, isIndexed: false, listKey: null, choices: [],
});
const rule = (change: Partial<Rule>): Rule => ({
  ruleKey: "r", declaredOn: "outage", kind: "Validation", condition: null, message: null, fieldKey: null, priority: 0, value: null, assignments: null, allowedOptions: [], ...change,
});
const type: ResolvedType = {
  key: "outage", name: "Outage", description: null, family: "WorkItem", parentKey: "incident", isAbstract: false, isCore: false, lineage: ["incident", "outage"],
  fields: [field("site", "Site", "Choice", ["HQ", "Depot"]), field("hours", "Hours", "WholeNumber")],
  rules: [
    rule({ ruleKey: "own_default", kind: "Default", fieldKey: "hours", value: 4 }),
    rule({ ruleKey: "limit_site", declaredOn: "incident", kind: "AllowedOptions", fieldKey: "site", allowedOptions: ["HQ"], condition: { "==": [{ var: "priority" }, 1] } }),
  ],
  warnings: [], lifecycle: null, coreFields: [],
};

describe("buildRule", () => {
  const input = { ...toRuleInput(), ruleKey: "my_rule" };
  const condition = { "==": [{ var: "priority" }, 1] };

  it("says what each kind still needs", () => {
    expect(buildRule({ ...input, ruleKey: "" })).toMatchObject({ errors: { ruleKey: expect.anything() as unknown, condition: "Add a condition.", message: expect.anything() as unknown } });
    expect(buildRule({ ...input, kind: "Default" })).toEqual({ errors: { fieldKey: "Choose a field.", value: "Enter a value." } });
    expect(buildRule({ ...input, kind: "Visible", fieldKey: "site" })).toEqual({ errors: { condition: "Add a condition." } });
    expect(buildRule({ ...input, kind: "AllowedOptions", fieldKey: "site" })).toEqual({ errors: { allowedOptions: "Tick at least one option." } });
    expect(buildRule({ ...input, kind: "SetFields" })).toEqual({ errors: { assignments: "Add at least one field." } });
    expect(buildRule({ ...input, kind: "SetFields", assignments: '{"priority": 1}', waiting: "Site" })).toEqual({ errors: { assignments: "Choose a value for Site, or remove it." } });
    expect(buildRule({ ...input, kind: "ReadOnly", fieldKey: "site", conditionValid: false })).toHaveProperty("errors.condition");
  });

  it("drops what was filled in for another kind", () => {
    const filled = { ...input, condition, message: "No.", fieldKey: "site", value: "HQ", assignments: '{"priority": 1}', allowedOptions: ["HQ"] };
    expect(buildRule(filled)).toMatchObject({ rule: { message: "No.", value: null, assignments: null, allowedOptions: null } });
    expect(buildRule({ ...filled, kind: "SetFields" })).toMatchObject({ rule: { message: null, fieldKey: null, value: null, assignments: { priority: 1 } } });
    expect(buildRule({ ...filled, kind: "ReadOnly" })).toMatchObject({ rule: { message: null, fieldKey: "site", value: null, assignments: null, allowedOptions: null } });
  });

  it("keeps false and zero as values", () => {
    expect(buildRule({ ...input, kind: "Default", fieldKey: "hours", value: 0 })).toMatchObject({ rule: { value: 0 } });
    expect(buildRule({ ...input, kind: "Default", fieldKey: "vip", value: false })).toMatchObject({ rule: { value: false } });
  });

  it("round-trips a saved rule", () => {
    const saved = type.rules[1];
    if (!saved) throw new Error("missing");
    expect(buildRule(toRuleInput(saved))).toMatchObject({ rule: { ruleKey: "limit_site", kind: "AllowedOptions", fieldKey: "site", allowedOptions: ["HQ"], condition: saved.condition } });
  });
});

describe("rule helpers", () => {
  it("describes rules in words", () => {
    expect(type.rules.map((r) => describeRule(r, type))).toEqual(["Hours starts as 4", "Site: HQ"]);
    expect(describeRule(rule({ kind: "SetFields", assignments: { "ext.site": "HQ", priority: 1 } }), type)).toBe("Sets Site, priority");
    expect(describeRule(rule({ kind: "Calculated", fieldKey: "hours", value: { "+": [1, 2] } }), type)).toBe("Hours is worked out by a formula");
  });

  it("never offers the status to set, and only a configuration item's own fields", () => {
    expect(setFieldsDialect.fields(type).map((f) => f.path)).toEqual(["title", "description", "priority", "assignmentGroupId", "assigneeId", "ext.site", "ext.hours"]);
    expect(setFieldsDialect.fields({ ...type, family: "ConfigurationItem" }).map((f) => f.path)).toEqual(["ext.site", "ext.hours"]);
  });

  it("samples the family's own record", () => {
    expect(JSON.parse(sampleRecord(type))).toMatchObject({ typeKey: "outage", priority: 3, ext: { site: null, hours: null } });
    expect(JSON.parse(sampleRecord({ ...type, family: "ConfigurationItem" }))).toMatchObject({ name: "Sample", status: "Active" });
  });
});

const state = vi.hoisted(() => ({ permissions: ["rules.manage"], own: [] as unknown[], save: vi.fn(), remove: vi.fn(), dryRun: vi.fn(), result: undefined as unknown }));
vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: state.permissions.map((permission) => ({ permission, scopes: [] })) } }),
  useTypes: () => ({ data: [{ key: "incident", name: "Incident" }] }),
  useType: () => ({ data: type, isPending: false, isError: false }),
  useGroups: () => ({ data: [] }),
}));
vi.mock("@/api/configuration", () => ({
  useOwnRules: () => ({ data: state.own, error: null }),
  useRule: (_type: string, key: string | null) => ({ isPending: false, isError: false, data: key === null ? undefined : { rule: { ...type.rules[0], isDisabled: false }, etag: '"3"' } }),
  useSaveRule: () => ({ mutate: state.save, reset: vi.fn(), isPending: false, error: null }),
  useDeleteRule: () => ({ mutate: state.remove, reset: vi.fn(), isPending: false, error: null }),
  useDryRunRules: () => ({ mutate: state.dryRun, isPending: false, error: null, data: state.result }),
}));

beforeEach(() => {
  state.permissions = ["rules.manage"];
  state.own = [];
  state.result = undefined;
  state.save.mockReset();
  state.remove.mockReset();
  state.dryRun.mockReset();
});

describe("RulesSection", () => {
  it("only shows the rules to people who can't manage them", async () => {
    state.permissions = ["metadata.manage"];
    renderWithRouter(<RulesSection type={type} />);
    const table = await screen.findByRole("table", { name: "Rules" });
    expect(within(table).getByText("Hours starts as 4")).toBeInTheDocument();
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });

  it("switches an inherited rule off, and back on by deleting the override", async () => {
    state.own = [{ ruleKey: "old_check", kind: "Validation", isDisabled: true }];
    const user = userEvent.setup();
    renderWithRouter(<RulesSection type={type} />);
    await user.click(await screen.findByRole("button", { name: "Switch off limit_site" }));
    expect(state.save).toHaveBeenCalledWith({ rule: expect.objectContaining({ ruleKey: "limit_site", kind: "AllowedOptions", isDisabled: true }) as unknown });
    await user.click(screen.getByRole("button", { name: "Switch on old_check" }));
    expect(state.remove).toHaveBeenCalledWith("old_check");
  });

  it("overrides an inherited rule as a new one with the same key and kind", async () => {
    const user = userEvent.setup();
    renderWithRouter(<RulesSection type={type} />);
    await user.click(await screen.findByRole("button", { name: "Override limit_site" }));
    expect(screen.getByRole("combobox", { name: "What it does" })).toBeDisabled();
    await user.click(screen.getByRole("checkbox", { name: "Depot" }));
    await user.click(screen.getByRole("button", { name: "Save rule" }));
    expect(state.save).toHaveBeenCalledWith({ rule: expect.objectContaining({ ruleKey: "limit_site", allowedOptions: ["HQ", "Depot"] }) as unknown, existing: undefined }, expect.anything());
  });

  it("saves changes to the type's own rule with its ETag", async () => {
    const user = userEvent.setup();
    renderWithRouter(<RulesSection type={type} />);
    await user.click(await screen.findByRole("button", { name: "Edit own_default" }));
    await user.clear(screen.getByRole("spinbutton", { name: "Value" }));
    await user.type(screen.getByRole("spinbutton", { name: "Value" }), "8");
    await user.click(screen.getByRole("button", { name: "Save rule" }));
    expect(state.save).toHaveBeenCalledWith({ rule: expect.objectContaining({ ruleKey: "own_default", value: 8 }) as unknown, existing: { etag: '"3"' } }, expect.anything());
  });

  it("tries the unsaved rule on a sample and shows what it did", async () => {
    state.result = {
      isValid: false,
      errors: [{ path: "ext.site", code: "required", message: "Site is required." }],
      appliedRules: [{ ruleKey: "calc", path: "ext.hours", previous: null, value: 24 }],
      record: {},
      form: { required: ["site"], readOnly: ["hours"], hidden: [], allowedOptions: {} },
    };
    const user = userEvent.setup();
    renderWithRouter(<RulesSection type={type} />);
    await user.click(await screen.findByRole("button", { name: "Add rule" }));
    expect(screen.getByRole("button", { name: "Try rules" })).toBeDisabled();
    await user.selectOptions(screen.getByRole("combobox", { name: "What it does" }), "Calculated value");
    await user.type(screen.getByRole("textbox", { name: /^Key/ }), "calc");
    await user.selectOptions(screen.getByRole("combobox", { name: /^Field/ }), "Hours");
    await user.click(screen.getByRole("button", { name: "Use a formula" }));
    await user.click(screen.getByRole("textbox", { name: /formula/ }));
    await user.paste('{"*": [{"var": "priority"}, 8]}');
    await user.click(screen.getByRole("button", { name: "Try rules" }));
    expect(state.dryRun).toHaveBeenCalledWith(expect.objectContaining({ previous: null, draftRule: expect.objectContaining({ ruleKey: "calc", value: { "*": [{ var: "priority" }, 8] } }) as unknown }));
    expect(screen.getByText("This record would not be saved:")).toBeInTheDocument();
    expect(screen.getByText("Site is required.", { exact: false })).toBeInTheDocument();
    expect(state.save).not.toHaveBeenCalled();
  });
});
