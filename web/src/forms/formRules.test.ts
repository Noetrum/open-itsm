import { describe, expect, it } from "vitest";
import { evaluateForm, isEmpty, toCreateRequest, type Field, type FormRecord, type Rule } from "./formRules";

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
      { ruleKey: "high_needs_detail", declaredOn: "x", kind: "Validation", condition: { "!=": [{ var: "ext.severity" }, "high"] }, message: "High severity needs review.", fieldKey: "severity", priority: 0 },
      { ruleKey: "broken", declaredOn: "x", kind: "Validation", condition: { nope: [] }, message: "Record rule failed.", fieldKey: null, priority: 0 },
    ];

    const result = evaluateForm([field({})], rules, record({ ext: { severity: "high" } }));

    expect(result.errors["ext.severity"]).toBe("High severity needs review.");
    // Unknown operators fail closed for validation rules too.
    expect(result.errors[""]).toBe("Record rule failed.");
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
