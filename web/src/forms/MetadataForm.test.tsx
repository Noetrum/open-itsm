import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import type { Field, Rule } from "./formRules";
import { MetadataForm } from "./MetadataForm";

const severity: Field = {
  key: "severity",
  label: "Severity",
  description: "How bad is it?",
  type: "Choice",
  declaredOn: "security_incident",
  isRequired: false,
  requiredWhen: { "<=": [{ var: "priority" }, 2] },
  options: ["low", "high"],
  referenceTypeKey: null,
  maxLength: null,
  isIndexed: false,
  listKey: null,
  choices: [
    { key: "low", label: "low", isActive: true },
    { key: "high", label: "high", isActive: true },
  ],
};

describe("MetadataForm", () => {
  it("marks a field required as soon as its required-when condition holds", async () => {
    const user = userEvent.setup();
    render(<MetadataForm typeKey="security_incident" fields={[severity]} rules={[]} onSubmit={vi.fn()} />);

    const severityLabel = () => document.querySelector('label[for="ext-severity"]');
    expect(severityLabel()).toHaveTextContent(/^Severity$/);

    await user.selectOptions(screen.getByLabelText("Priority"), "1");

    expect(severityLabel()).toHaveTextContent(/^Severity \*\(required\)$/);
  });

  it("blocks submission until required fields are filled, then submits the record", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    render(<MetadataForm typeKey="security_incident" fields={[severity]} rules={[]} onSubmit={onSubmit} />);

    await user.type(screen.getByLabelText(/Title/), "Suspicious login");
    await user.selectOptions(screen.getByLabelText("Priority"), "1");
    await user.click(screen.getByRole("button", { name: "Create" }));

    expect(onSubmit).not.toHaveBeenCalled();
    expect(screen.getByText("Severity is required.")).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText(/Severity/), "high");
    await user.click(screen.getByRole("button", { name: "Create" }));

    expect(onSubmit).toHaveBeenCalledWith(
      expect.objectContaining({ title: "Suspicious login", priority: 1, ext: { severity: "high" } }),
      {},
    );
  });

  it("shows server errors until the field is edited", async () => {
    const user = userEvent.setup();
    render(
      <MetadataForm
        typeKey="security_incident"
        fields={[severity]}
        rules={[]}
        serverErrors={{ "ext.severity": "Severity must be one of the allowed options." }}
        onSubmit={vi.fn()}
      />,
    );

    expect(screen.getByText("Severity must be one of the allowed options.")).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText(/Severity/), "low");
    expect(screen.queryByText("Severity must be one of the allowed options.")).toBeNull();
  });

  it("applies field rules live: hides, disables, calculates and narrows options", async () => {
    const user = userEvent.setup();
    const notes: Field = { ...severity, key: "notes", label: "Notes", description: null, type: "Text", requiredWhen: null, options: [] };
    const score: Field = { ...notes, key: "score", label: "Score", type: "WholeNumber" };
    const base = { declaredOn: "security_incident", condition: null, message: null, fieldKey: null, priority: 0, value: null, assignments: null, allowedOptions: [] };
    const rules: Rule[] = [
      { ...base, ruleKey: "show_notes", kind: "Visible", fieldKey: "notes", condition: { "==": [{ var: "ext.severity" }, "high"] } },
      { ...base, ruleKey: "score", kind: "Calculated", fieldKey: "score", value: { if: [{ "==": [{ var: "ext.severity" }, "high"] }, 10, 1] } },
      { ...base, ruleKey: "p1_high_only", kind: "AllowedOptions", fieldKey: "severity", allowedOptions: ["high"], condition: { "==": [{ var: "priority" }, 1] } },
    ];
    render(<MetadataForm typeKey="security_incident" fields={[severity, notes, score]} rules={rules} onSubmit={vi.fn()} />);

    expect(screen.queryByLabelText("Notes")).toBeNull();
    expect(screen.getByLabelText("Score")).toBeDisabled();
    expect(screen.getByLabelText("Score")).toHaveValue(1);

    await user.selectOptions(screen.getByLabelText(/Severity/), "high");
    expect(screen.getByLabelText("Notes")).toBeInTheDocument();
    expect(screen.getByLabelText("Score")).toHaveValue(10);

    await user.selectOptions(screen.getByLabelText("Priority"), "1");
    const options = Array.from(screen.getByLabelText<HTMLSelectElement>(/Severity/).options, (o) => o.value);
    expect(options).toEqual(["", "high"]);
  });

  it("does not submit values of fields that are hidden", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    const notes: Field = { ...severity, key: "notes", label: "Notes", description: null, type: "Text", requiredWhen: null, options: [] };
    const showNotes: Rule = {
      ruleKey: "show_notes", declaredOn: "security_incident", kind: "Visible", fieldKey: "notes", condition: { "==": [{ var: "ext.severity" }, "high"] },
      message: null, priority: 0, value: null, assignments: null, allowedOptions: [],
    };
    render(<MetadataForm typeKey="security_incident" fields={[severity, notes]} rules={[showNotes]} onSubmit={onSubmit} />);

    await user.type(screen.getByLabelText(/Title/), "Phishing");
    await user.selectOptions(screen.getByLabelText(/Severity/), "high");
    await user.type(screen.getByLabelText("Notes"), "typed while visible");
    await user.selectOptions(screen.getByLabelText(/Severity/), "low");
    await user.click(screen.getByRole("button", { name: "Create" }));

    expect(onSubmit).toHaveBeenCalledWith(expect.objectContaining({ ext: { severity: "low" } }), {});
  });
});
