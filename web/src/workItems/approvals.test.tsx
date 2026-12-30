import * as confirms from "@/components/ui/confirm";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { Approval, PendingApproval } from "@/api/queries";
import { ApprovalsPage } from "@/routes/ApprovalsPage";
import { renderWithRouter } from "@/test/renderWithRouter";
import { approvalStatusLabel, approvalTone, canApprove, decisionError } from "./approvalModel";
import { WorkItemApprovals } from "./WorkItemApprovals";

const mutate = vi.fn();
let approvals: Approval[] = [];
let mine: PendingApproval[] = [];
let permissions: string[] = [];

vi.mock("@/api/queries", () => ({
  useWorkItemApprovals: () => ({ isPending: false, isError: false, data: approvals }),
  useMyApprovals: () => ({ isPending: false, isError: false, data: mine }),
  useChangeApproval: () => ({ mutate, isPending: false, error: null }),
  useMe: () => ({ isPending: false, data: { permissions: permissions.map((permission) => ({ permission })) } }),
}));

const person = (id: string, displayName: string) => ({ id, displayName });

function approval(overrides: Partial<Approval> = {}): Approval {
  return {
    id: "a-1",
    workItemId: "w-1",
    policyKey: "normal_change",
    policyName: "Normal change",
    status: "Pending",
    currentStage: 0,
    stages: [
      { key: "team", name: "Team approval", source: "AssignmentGroup", status: "Pending", approvers: [person("p-1", "Lee Lead")], decisions: [] },
      { key: "cab", name: "Change advisory board", source: "Group", status: "Waiting", approvers: [person("p-2", "Cam Cab")], decisions: [] },
    ],
    requestedBy: person("p-0", "Mia Manager"),
    requestComment: "Needed before the audit",
    requestedAt: "2026-12-26T10:00:00Z",
    completedAt: null,
    canDecide: false,
    ...overrides,
  };
}

beforeEach(() => {
  mutate.mockReset();
  approvals = [];
  mine = [];
  permissions = [];
});

describe("approval model", () => {
  it("needs workitems.approve to approve and a reason to reject", () => {
    expect(canApprove({ permissions: [{ permission: "workitems.approve" }] })).toBe(true);
    expect(canApprove({ permissions: [{ permission: "workitems.update" }] })).toBe(false);
    expect(canApprove(undefined)).toBe(false);
    expect(decisionError("Rejected", "  ")).toMatch(/why/);
    expect(decisionError("Approved", "")).toBeNull();
    expect(decisionError("Approved", "x".repeat(2001))).toMatch(/2000/);
  });

  it("labels and colors states, keeping unknown ones neutral", () => {
    expect(approvalStatusLabel("Cancelled")).toBe("Withdrawn");
    expect(approvalStatusLabel("Superseded")).toBe("Superseded by an edit");
    expect(approvalStatusLabel("Expired")).toBe("Expired without a decision");
    expect(approvalStatusLabel("Escalated")).toBe("Escalated");
    expect(approvalTone("Approved")).toBe("success");
    expect(approvalTone("Escalated")).toBe("neutral");
  });
});

describe("WorkItemApprovals", () => {
  it("shows nothing for catalog requests that need no approval", () => {
    const { container } = render(<WorkItemApprovals workItemId="w-1" canRequest hideWhenNone />);
    expect(container).toBeEmptyDOMElement();
  });

  it("offers to request approval when none is under way", () => {
    render(<WorkItemApprovals workItemId="w-1" canRequest />);
    fireEvent.click(screen.getByRole("button", { name: "Request approval" }));
    expect(mutate).toHaveBeenCalledWith({ action: "request" });
  });

  it("shows stages, approvers and decisions, and lets the requester withdraw a pending request", async () => {
    approvals = [approval()];
    vi.spyOn(confirms, "confirmAction").mockResolvedValue(true);
    render(<WorkItemApprovals workItemId="w-1" canRequest />);
    expect(screen.queryByRole("button", { name: "Request approval" })).toBeNull();
    expect(screen.getByText("Approvers: Lee Lead")).toBeInTheDocument();
    expect(screen.getByText("Needed before the audit")).toBeInTheDocument();
    expect(screen.getByText("Not reached")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Withdraw" }));
    await waitFor(() => expect(mutate).toHaveBeenCalledWith({ action: "cancel", approvalId: "a-1" }));
  });

  it("lets a named approver approve, and asks for a reason before rejecting", () => {
    approvals = [approval({ canDecide: true })];
    render(<WorkItemApprovals workItemId="w-1" canRequest={false} />);
    expect(screen.queryByRole("button", { name: "Withdraw" })).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Reject" }));
    expect(screen.getByRole("alert")).toHaveTextContent(/why/);
    expect(mutate).not.toHaveBeenCalled();
    fireEvent.change(screen.getByLabelText(/Your decision/), { target: { value: "Fine by me" } });
    fireEvent.click(screen.getByRole("button", { name: "Approve" }));
    expect(mutate).toHaveBeenCalledWith({ action: "decide", approvalId: "a-1", verdict: "Approved", comment: "Fine by me" });
  });

  it("shows decision comments as text", () => {
    approvals = [
      approval({
        status: "Rejected",
        stages: [
          { key: "team", name: "Team approval", source: "AssignmentGroup", status: "Rejected", approvers: [person("p-1", "Lee Lead")], decisions: [{ person: person("p-1", "Lee Lead"), verdict: "Rejected", comment: "<b>No backout</b>", decidedAt: "2026-12-26T11:00:00Z" }] },
        ],
      }),
    ];
    render(<WorkItemApprovals workItemId="w-1" canRequest />);
    expect(screen.getByText(/<b>No backout<\/b>/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Request approval" })).toBeInTheDocument();
  });
});

describe("ApprovalsPage", () => {
  it("says when nothing is waiting", async () => {
    renderWithRouter(<ApprovalsPage />);
    expect(await screen.findByText("Nothing is waiting for your decision.")).toBeInTheDocument();
  });

  it("shows managers without any permission a request with its answers, without a link they can't follow", async () => {
    mine = [
      {
        approval: approval({ canDecide: true }),
        item: {
          id: "w-2",
          number: "REQ000002",
          typeKey: "service_request",
          coreTypeKey: "service_request",
          title: "Access to an application",
          description: null,
          status: "new",
          changeType: null,
          risk: null,
          impact: null,
          plannedStartAt: null,
          plannedEndAt: null,
          implementationPlan: null,
          backoutPlan: null,
          testPlan: null,
          requester: person("p-5", "Uma User"),
          requestedFor: null,
          businessJustification: "Month-end <b>cover</b>",
          catalogRequest: { itemKey: "application_access", itemName: "Access to an application", answers: [{ key: "application", label: "Which application?", type: "Choice", value: "Payroll", text: "Payroll" }] },
        },
      },
    ];
    renderWithRouter(<ApprovalsPage />);
    expect(await screen.findByText("Which application?")).toBeInTheDocument();
    expect(screen.getByText("Payroll")).toBeInTheDocument();
    expect(screen.getByText("Month-end <b>cover</b>")).toBeInTheDocument();
    expect(screen.queryByText("Change type")).toBeNull();
    expect(screen.queryByRole("link", { name: "REQ000002" })).toBeNull();
    expect(screen.getByRole("button", { name: "Approve" })).toBeInTheDocument();
  });

  it("lists what is waiting, with the change's plans", async () => {
    permissions = ["workitems.approve"];
    mine = [
      {
        approval: approval({ canDecide: true }),
        item: {
          id: "w-1",
          number: "CHG000001",
          typeKey: "change",
          coreTypeKey: "change",
          requester: person("p-0", "Mia Manager"),
          requestedFor: null,
          businessJustification: null,
          catalogRequest: null,
          title: "Replace the core switch",
          description: null,
          status: "new",
          changeType: "normal",
          risk: 2,
          impact: null,
          plannedStartAt: null,
          plannedEndAt: null,
          implementationPlan: "Swap at midnight.",
          backoutPlan: "Swap back.",
          testPlan: null,
        },
      },
    ];
    renderWithRouter(<ApprovalsPage />);
    expect(await screen.findByText("Replace the core switch")).toBeInTheDocument();
    expect(screen.getByText("Swap back.")).toBeInTheDocument();
    expect(screen.getByText("Not planned")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Approve" })).toBeInTheDocument();
  });
});
