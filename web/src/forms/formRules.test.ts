import { describe, expect, it } from "vitest";
import { choicesFor, evaluateForm, isEmpty, toCreateRequest, toUpdatePatch, withoutHidden, type Field, type FormRecord, type Rule } from "./formRules";

const field = (overrides: Partial<Field>): Field => ({
  key: "severity",
  label: "Severity",
  description: null,
  type: "Choice",
  declaredOn: "security_incident",
  isRequired: false,
  requiredWhen: null,
  options: ["low", "high"],
  referenceTypeKey: null,
  maxLength: null,
  isIndexed: false,
  listKey: null,
  choices: [
    { key: "low", label: "low", isActive: true },
    { key: "high", label: "high", isActive: true },
  ],
  ...overrides,
});

const record = (overrides: Partial<FormRecord> = {}): FormRecord => ({
  typeKey: "security_incident",
  title: "Phishing email",
  description: "",
  priority: 3,
  ext: {},
  ...overrides,
});

const rule = (overrides: Partial<Rule> & Pick<Rule, "ruleKey" | "kind">): Rule => ({
  declaredOn: "security_incident",
  condition: null,
  message: null,
  fieldKey: null,
  priority: 0,
  value: null,
  assignments: null,
  allowedOptions: [],
  ...overrides,
});

const requiredWhenUrgent = field({ requiredWhen: { "<=": [{ var: "priority" }, 2] } });

describe("evaluateForm", () => {
  it("requires the title", () => {
    expect(evaluateForm([], [], record({ title: "  " })).errors.title).toBe("Title is required.");
  });

  it("applies required-when against core fields, like the server", () => {
    expect(evaluateForm([requiredWhenUrgent], [], record({ priority: 3 })).required.has("severity")).toBe(false);

    const urgent = evaluateForm([requiredWhenUrgent], [], record({ priority: 1 }));
    expect(urgent.required.has("severity")).toBe(true);
    expect(urgent.errors["ext.severity"]).toBe("Severity is required.");

    expect(evaluateForm([requiredWhenUrgent], [], record({ priority: 1, ext: { severity: "high" } })).errors).toEqual({});
  });

  it("treats a required-when it can't evaluate as required (fail closed)", () => {
    const unknownOperator = field({ requiredWhen: { inGroup: ["x"] } });
    expect(evaluateForm([unknownOperator], [], record()).required.has("severity")).toBe(true);
  });

  it("reports failed validation rules on their field or the record", () => {
    const rules: Rule[] = [
      rule({ ruleKey: "high_needs_detail", kind: "Validation", condition: { "!=": [{ var: "ext.severity" }, "high"] }, message: "High severity needs review.", fieldKey: "severity" }),
      rule({ ruleKey: "broken", kind: "Validation", condition: { nope: [] }, message: "Record rule failed." }),
    ];

    const result = evaluateForm([field({})], rules, record({ ext: { severity: "high" } }));

    expect(result.errors["ext.severity"]).toBe("High severity needs review.");
    // Unknown operators fail closed for validation rules too.
    expect(result.errors[""]).toBe("Record rule failed.");
  });
});

describe("evaluateForm with field rules", () => {
  const impact = field({ key: "impact", label: "Impact", options: ["low", "high"] });
  const score = field({ key: "score", label: "Score", type: "WholeNumber", options: [] });
  const notes = field({ key: "notes", label: "Notes", type: "Text", options: [] });

  it("shows defaults and calculated values without changing the user's input", () => {
    const rules = [
      rule({ ruleKey: "default_impact", kind: "Default", fieldKey: "impact", value: "low" }),
      rule({ ruleKey: "score", kind: "Calculated", fieldKey: "score", value: { if: [{ "==": [{ var: "ext.impact" }, "high"] }, 10, 1] } }),
    ];
    const input = record({ ext: {} });

    const result = evaluateForm([impact, score], rules, input);

    expect(result.ext).toEqual({ impact: "low", score: 1 });
    expect(result.readOnly.has("score")).toBe(true);
    expect(input.ext).toEqual({});
    expect(evaluateForm([impact, score], rules, record({ ext: { impact: "high" } })).ext.score).toBe(10);
  });

  it("hides fields whose visibility rules don't hold", () => {
    const rules = [rule({ ruleKey: "show_notes", kind: "Visible", fieldKey: "notes", condition: { "==": [{ var: "ext.impact" }, "high"] } })];

    expect(evaluateForm([impact, notes], rules, record({ ext: { impact: "low" } })).hidden.has("notes")).toBe(true);
    expect(evaluateForm([impact, notes], rules, record({ ext: { impact: "high" } })).hidden.has("notes")).toBe(false);
  });

  it("narrows choice options and reports a value that is no longer allowed", () => {
    const rules = [rule({ ruleKey: "p1_high_only", kind: "AllowedOptions", fieldKey: "impact", allowedOptions: ["high"], condition: { "==": [{ var: "priority" }, 1] } })];

    const result = evaluateForm([impact], rules, record({ priority: 1, ext: { impact: "low" } }));

    expect(result.allowedOptions.get("impact")).toEqual(["high"]);
    expect(result.errors["ext.impact"]).toBe("Impact must be one of: high.");
  });

  it("leaves before-save rules to the server", () => {
    const rules = [rule({ ruleKey: "p1", kind: "SetFields", assignments: { "ext.notes": "set on save" } })];

    expect(evaluateForm([notes], rules, record()).ext).toEqual({});
  });
});

describe("isEmpty", () => {
  it.each([[undefined], [null], [""], [[]]])("%j is empty", (value) => expect(isEmpty(value)).toBe(true));
  it.each([[0], [false], [" "], [["a"]]])("%j is a value", (value) => expect(isEmpty(value)).toBe(false));
});

describe("toCreateRequest", () => {
  it("omits empty extension values and blank descriptions", () => {
    const request = toCreateRequest(record({ title: " Printer ", description: " ", ext: { severity: "", tags: [], count: 0 } }));
    expect(request).toMatchObject({ title: "Printer", description: null, ext: { count: 0 } });
  });
});

describe("withoutHidden", () => {
  it("drops values of hidden fields only", () => {
    expect(withoutHidden(record({ ext: { notes: "typed earlier", impact: "high" } }), new Set(["notes"])).ext).toEqual({ impact: "high" });
  });
});

describe("toUpdatePatch", () => {
  const stored = record({ title: "VPN down", description: "Since 9am", priority: 3, ext: { impact: "low", notes: "stored", vendor: "VT-1" } });

  it("contains only what changed and clears emptied visible fields with null", () => {
    const edited = record({ ...stored, priority: 1, ext: { impact: "high", notes: "stored", vendor: "" } });

    expect(toUpdatePatch(stored, edited, new Set())).toEqual({ priority: 1, ext: { impact: "high", vendor: null } });
  });

  it("leaves hidden fields out entirely so their stored values are kept", () => {
    const edited = record({ ...stored, ext: { impact: "high", notes: "", vendor: "VT-2" } });

    const patch = toUpdatePatch(stored, edited, new Set(["notes", "vendor"]));

    expect(patch).toEqual({ ext: { impact: "high" } });
    expect(patch.ext).not.toHaveProperty("notes");
  });

  it("is empty when nothing visible changed", () => {
    expect(toUpdatePatch(stored, record({ ...stored, ext: { ...stored.ext, notes: "changed while hidden" } }), new Set(["notes"]))).toEqual({});
  });
});

describe("choicesFor", () => {
  const listed = field({
    options: [],
    listKey: "severities",
    choices: [
      { key: "low", label: "Low", isActive: true },
      { key: "high", label: "High", isActive: true },
      { key: "legacy", label: "Legacy", isActive: false },
    ],
  });

  it("offers active list values with their labels", () => {
    expect(choicesFor(listed, null)).toEqual([
      { key: "low", label: "Low" },
      { key: "high", label: "High" },
    ]);
  });

  it("keeps an inactive value the record already holds", () => {
    expect(choicesFor(listed, "legacy").map((c) => c.key)).toEqual(["low", "high", "legacy"]);
    expect(choicesFor(listed, ["legacy"]).at(-1)).toEqual({ key: "legacy", label: "Legacy" });
  });

  it("narrows to allowed options but keeps the current value", () => {
    expect(choicesFor(listed, "low", ["high"]).map((c) => c.key)).toEqual(["high", "low"]);
  });

  it("shows unknown stored keys as-is", () => {
    expect(choicesFor(listed, "gone").at(-1)).toEqual({ key: "gone", label: "gone" });
  });

  it("falls back to inline options", () => {
    expect(choicesFor(field({ choices: [] }), null).map((c) => c.label)).toEqual(["low", "high"]);
  });
});
