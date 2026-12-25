import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import type { Field } from "./formRules";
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
};

describe("MetadataForm", () => {
  it("marks a field required as soon as its required-when condition holds", async () => {
    const user = userEvent.setup();
    render(<MetadataForm typeKey="security_incident" fields={[severity]} rules={[]} onSubmit={vi.fn()} />);

    const severityLabel = () => document.querySelector('label[for="ext-severity"]');
    expect(severityLabel()).toHaveTextContent(/^Severity$/);

    await user.selectOptions(screen.getByLabelText("Priority"), "1");

    expect(severityLabel()).toHaveTextContent(/^Severity \*$/);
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
});
