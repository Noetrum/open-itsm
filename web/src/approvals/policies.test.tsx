import { fireEvent, render, screen, within } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { ApprovalPolicy } from "@/api/queries";
import { PolicyForm } from "./PolicyForm";
import { buildApprovalPolicyRequest, describeStage, moveStage, newStage, toRows, type PolicyInput, type StageRow } from "./policyModel";

vi.mock("@/api/queries", () => ({
  usePerson: (id: string | null) => ({ data: id ? { id, displayName: "Pat Person" } : undefined, isError: false }),
  usePeopleSearch: () => ({ data: [], isFetching: false, isError: false }),
}));

const personId = "6f9619ff-8b86-d011-b42d-00cf4fc964ff";
const stage = (overrides: Partial<StageRow> = {}): StageRow => ({ key: "cab", name: "CAB", source: "Group", groupKey: "cab", personId: "", approverGroupSuffix: "-approvers", ...overrides });
const input = (overrides: Partial<PolicyInput> = {}): PolicyInput => ({
  coreTypeKey: "change",
  key: "normal_change",
  name: " Normal change ",
  description: "",
  changeType: "normal",
  isActive: true,
  stages: [stage()],
  ...overrides,
});

const policy: ApprovalPolicy = {
  key: "normal_change",
  name: "Normal change",
  description: null,
  coreTypeKey: "change",
  changeType: "major",
  isActive: true,
  stages: [
    { key: "team", name: "Team approval", source: "AssignmentGroup", groupKey: null, personId: null },
    { key: "owner", name: "Service owner", source: "Person", groupKey: null, personId },
  ],
  updatedAt: "2026-12-26T10:00:00Z",
};

const changeTypes = [
  { key: "normal", label: "Normal" },
  { key: "emergency", label: "Emergency" },
];

describe("approval policy model", () => {
  it("builds a trimmed request that keeps only what each stage's source uses", () => {
    const built = buildApprovalPolicyRequest(
      input({ stages: [stage({ personId }), stage({ key: "owner", name: "Owner", source: "Person", personId, groupKey: "cab" }), stage({ key: "team", source: "AssignmentGroup" }), stage({ key: "approvers", source: "TeamApprovers" })] }),
    );
    expect(built).toEqual({
      request: {
        key: "normal_change",
        name: "Normal change",
        description: null,
        coreTypeKey: "change",
        changeType: "normal",
        isActive: true,
        stages: [
          { key: "cab", name: "CAB", source: "Group", groupKey: "cab", personId: null, approverGroupSuffix: null },
          { key: "owner", name: "Owner", source: "Person", groupKey: null, personId, approverGroupSuffix: null },
          { key: "team", name: "CAB", source: "AssignmentGroup", groupKey: null, personId: null, approverGroupSuffix: null },
          { key: "approvers", name: "CAB", source: "TeamApprovers", groupKey: null, personId: null, approverGroupSuffix: "-approvers" },
        ],
      },
    });
  });

  it.each([
    [{ key: "Normal" }, /key/],
    [{ name: " " }, /name/],
    [{ changeType: "" }, /change type/],
    [{ stages: [] }, /at least one stage/],
    [{ stages: Array.from({ length: 6 }, (_, i) => stage({ key: `s_${i}` })) }, /at most 5/],
    [{ stages: [stage({ groupKey: "" })] }, /Stage 1: choose the approving group/],
    [{ stages: [stage(), stage({ key: "owner", source: "Person", personId: "not-an-id" })] }, /Stage 2: choose the approving person/],
    [{ stages: [stage(), stage()] }, /own key/],
    [{ stages: [stage({ source: "TeamApprovers", approverGroupSuffix: "Team Approvers" })] }, /Stage 1: the approvers group suffix/],
    [{ stages: [stage({ source: "TeamApprovers", approverGroupSuffix: "approvers" })] }, /Stage 1: the approvers group suffix/],
    [{ stages: [stage({ source: "TeamApprovers", approverGroupSuffix: " " })] }, /Stage 1: the approvers group suffix/],
  ] satisfies [Partial<PolicyInput>, RegExp][])("refuses %o", (overrides, message) => {
    const built = buildApprovalPolicyRequest(input(overrides));
    expect("error" in built && built.error).toMatch(message);
  });

  it("adds stages with unused keys and moves them within bounds", () => {
    const rows = [stage({ key: "stage_2" }), stage({ key: "b" })];
    expect(newStage(rows).key).toBe("stage_3");
    expect(moveStage(rows, 1, -1).map((r) => r.key)).toEqual(["b", "stage_2"]);
    expect(moveStage(rows, 0, -1).map((r) => r.key)).toEqual(["stage_2", "b"]);
  });

  it("describes who approves, by group name when known", () => {
    expect(describeStage({ source: "Group", groupKey: "cab" }, new Map([["cab", "Change advisory board"]]))).toBe("Members of Change advisory board");
    expect(describeStage({ source: "Group", groupKey: "ecab" })).toBe("Members of group 'ecab'");
    expect(describeStage({ source: "AssignmentGroup" })).toBe("Members of the item's assignment group");
    expect(describeStage({ source: "TeamApprovers", approverGroupSuffix: "-approvers" })).toMatch(/approvers group \(its key \+ '-approvers'\)/);
    expect(toRows(policy.stages)[0]?.approverGroupSuffix).toBe("-approvers");
    expect(toRows(policy.stages)[1]).toEqual({ key: "owner", name: "Service owner", source: "Person", groupKey: "", personId, approverGroupSuffix: "-approvers" });
  });

});

const firstStage = () => {
  const [first] = screen.getAllByRole("listitem");
  if (!first) throw new Error("No stages shown");
  return within(first);
};

describe("PolicyForm", () => {
  const onSubmit = vi.fn();
  beforeEach(() => onSubmit.mockReset());

  it("creates a policy with a named group as its stage", () => {
    render(<PolicyForm changeTypes={changeTypes} groups={[{ key: "cab", label: "Change advisory board" }]} canReadPeople submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    fireEvent.change(screen.getByLabelText("Name", { selector: "input[placeholder='Normal change']" }), { target: { value: "Emergency change" } });
    fireEvent.change(screen.getByLabelText("Key", { selector: "input[placeholder='normal_change']" }), { target: { value: "emergency_change" } });
    fireEvent.change(screen.getByLabelText("Change type"), { target: { value: "emergency" } });

    fireEvent.click(screen.getByRole("button", { name: "Create policy" }));
    expect(screen.getByRole("alert")).toHaveTextContent("Stage 1: give it a name.");
    expect(onSubmit).not.toHaveBeenCalled();

    const first = firstStage();
    fireEvent.change(first.getByLabelText("Name"), { target: { value: "ECAB" } });
    fireEvent.change(first.getByLabelText("Group"), { target: { value: "cab" } });
    fireEvent.click(screen.getByRole("button", { name: "Create policy" }));

    expect(onSubmit).toHaveBeenCalledWith(
      expect.objectContaining({ key: "emergency_change", changeType: "emergency", stages: [{ key: "stage_1", name: "ECAB", source: "Group", groupKey: "cab", personId: null, approverGroupSuffix: null }] }),
    );
  });

  it("edits an existing policy, keeping an inactive change type and showing people by name", () => {
    render(<PolicyForm initial={policy} changeTypes={changeTypes} groups={[]} canReadPeople submitting={false} serverErrors={{ stages: "Each stage key may appear once." }} onSubmit={onSubmit} />);
    expect(screen.getByRole("option", { name: "major (inactive)" })).toBeInTheDocument();
    expect(screen.getByText("Pat Person")).toBeInTheDocument();
    expect(screen.getByRole("alert")).toHaveTextContent("stages: Each stage key may appear once.");

    fireEvent.click(screen.getByRole("button", { name: "Move stage 2 up" }));
    fireEvent.click(screen.getByRole("button", { name: "Remove stage 2" }));
    fireEvent.click(screen.getByRole("button", { name: "Save policy" }));
    expect(onSubmit).toHaveBeenCalledWith(expect.objectContaining({ changeType: "major", stages: [{ key: "owner", name: "Service owner", source: "Person", groupKey: null, personId, approverGroupSuffix: null }] }));
  });

  it("starts team stages on each team's approvers group", () => {
    render(<PolicyForm changeTypes={changeTypes} groups={[]} canReadPeople submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    fireEvent.change(screen.getByLabelText("Name", { selector: "input[placeholder='Normal change']" }), { target: { value: "Normal change" } });
    fireEvent.change(screen.getByLabelText("Key", { selector: "input[placeholder='normal_change']" }), { target: { value: "normal_change" } });
    fireEvent.change(screen.getByLabelText("Change type"), { target: { value: "normal" } });
    const first = firstStage();
    fireEvent.change(first.getByLabelText("Name"), { target: { value: "Team" } });
    fireEvent.change(first.getByLabelText("Approved by"), { target: { value: "TeamApprovers" } });
    expect(first.getByLabelText("Approvers group suffix")).toHaveValue("-approvers");
    expect(first.getByText(/for example network-approvers/)).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Create policy" }));
    expect(onSubmit).toHaveBeenCalledWith(
      expect.objectContaining({ stages: [{ key: "stage_1", name: "Team", source: "TeamApprovers", groupKey: null, personId: null, approverGroupSuffix: "-approvers" }] }),
    );
  });

  it("creates a catalog request policy given by the requester's manager, without a change type", () => {
    render(<PolicyForm changeTypes={changeTypes} groups={[]} canReadPeople submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    fireEvent.change(screen.getByLabelText("Name", { selector: "input[placeholder='Normal change']" }), { target: { value: "Manager approval" } });
    fireEvent.change(screen.getByLabelText("Key", { selector: "input[placeholder='normal_change']" }), { target: { value: "manager_approval" } });
    fireEvent.change(screen.getByLabelText("Covers"), { target: { value: "service_request" } });
    expect(screen.queryByLabelText("Change type")).toBeNull();
    const first = firstStage();
    fireEvent.change(first.getByLabelText("Name"), { target: { value: "Manager" } });
    fireEvent.change(first.getByLabelText("Approved by"), { target: { value: "RequesterManager" } });

    fireEvent.click(screen.getByRole("button", { name: "Create policy" }));
    expect(onSubmit).toHaveBeenCalledWith(
      expect.objectContaining({
        coreTypeKey: "service_request",
        changeType: null,
        stages: [{ key: "stage_1", name: "Manager", source: "RequesterManager", groupKey: null, personId: null, approverGroupSuffix: null }],
      }),
    );
  });

  it("asks for group keys and person ids when the directory can't be read", () => {
    render(<PolicyForm initial={policy} changeTypes={changeTypes} groups={null} canReadPeople={false} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    expect(screen.getByPlaceholderText("Person id")).toHaveValue(personId);
    const first = firstStage();
    fireEvent.change(first.getByLabelText("Approved by"), { target: { value: "Group" } });
    expect(first.getByPlaceholderText("Group key, e.g. cab")).toBeInTheDocument();
  });

  it("allows at most five stages", () => {
    render(<PolicyForm changeTypes={changeTypes} groups={[]} canReadPeople={false} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    const add = screen.getByRole("button", { name: "Add stage" });
    for (let i = 0; i < 4; i++) fireEvent.click(add);
    expect(screen.getAllByRole("listitem")).toHaveLength(5);
    expect(add).toBeDisabled();
  });
});
