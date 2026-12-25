import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { builderFields } from "./conditionModel";
import { ConditionBuilder } from "./ConditionBuilder";

const fields = builderFields([], [{ key: "waiting", label: "Waiting on customer" }]);

describe("ConditionBuilder", () => {
  it("builds JSON Logic from rows", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<ConditionBuilder fields={fields} initial={null} onChange={onChange} />);

    await user.click(screen.getByRole("button", { name: "Add condition" }));
    await user.selectOptions(screen.getByLabelText("Condition 1 field"), "priority");
    await user.selectOptions(screen.getByLabelText("Condition 1 operator"), "<=");
    await user.type(screen.getByLabelText("Condition 1 value"), "2");

    expect(onChange).toHaveBeenLastCalledWith({ "<=": [{ var: "priority" }, 2] }, true);

    await user.click(screen.getByRole("button", { name: "Add condition" }));
    await user.selectOptions(screen.getByLabelText("Condition 2 field"), "event.toStatus");
    await user.selectOptions(screen.getByLabelText("Condition 2 value"), "waiting");
    await user.selectOptions(screen.getByLabelText("Match"), "or");

    expect(onChange).toHaveBeenLastCalledWith({ or: [{ "<=": [{ var: "priority" }, 2] }, { "==": [{ var: "event.toStatus" }, "waiting"] }] }, true);

    await user.click(screen.getByRole("button", { name: "Remove condition 1" }));
    expect(onChange).toHaveBeenLastCalledWith({ "==": [{ var: "event.toStatus" }, "waiting"] }, true);
  });

  it("resets an operator the new field doesn't support", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<ConditionBuilder fields={fields} initial={{ ">": [{ var: "priority" }, 3] }} onChange={onChange} />);

    await user.selectOptions(screen.getByLabelText("Condition 1 field"), "title");

    expect(onChange).toHaveBeenLastCalledWith({ "==": [{ var: "title" }, "3"] }, true);
  });

  it("hides the value for operators that take none", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<ConditionBuilder fields={fields} initial={{ "==": [{ var: "status" }, "waiting"] }} onChange={onChange} />);

    await user.selectOptions(screen.getByLabelText("Condition 1 operator"), "changed");

    expect(screen.queryByLabelText("Condition 1 value")).not.toBeInTheDocument();
    expect(onChange).toHaveBeenLastCalledWith({ in: ["status", { var: "event.changedFields" }] }, true);
  });

  it("opens complex conditions as JSON and only offers the visual editor when it can show them", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<ConditionBuilder fields={fields} initial={{ and: [{ or: [{ "==": [{ var: "priority" }, 1] }] }] }} onChange={onChange} />);

    const json = screen.getByLabelText("Condition (JSON Logic)");
    expect(screen.getByRole("button", { name: "Edit visually" })).toBeDisabled();

    await user.clear(json);
    await user.type(json, "{{");
    expect(screen.getByRole("alert")).toHaveTextContent("isn't valid JSON");
    expect(onChange).toHaveBeenLastCalledWith(null, false);

    await user.clear(json);
    await user.click(json);
    await user.paste('{"==": [{"var": "priority"}, 1]}');
    expect(onChange).toHaveBeenLastCalledWith({ "==": [{ var: "priority" }, 1] }, true);

    await user.click(screen.getByRole("button", { name: "Edit visually" }));
    expect(screen.getByLabelText("Condition 1 field")).toHaveValue("priority");
  });

  it("rejects JSON that isn't an object", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<ConditionBuilder fields={fields} initial={null} onChange={onChange} />);

    await user.click(screen.getByRole("button", { name: "Edit as JSON" }));
    await user.click(screen.getByLabelText("Condition (JSON Logic)"));
    await user.paste("[1]");

    expect(screen.getByRole("alert")).toHaveTextContent("must be a JSON object");
    expect(onChange).toHaveBeenLastCalledWith(null, false);
  });
});
