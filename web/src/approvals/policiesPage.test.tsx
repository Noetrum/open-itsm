import { screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { ApprovalPoliciesPage } from "@/routes/ApprovalPoliciesPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const stages = [{ key: "cab", name: "CAB", source: "Group", groupKey: "cab", personId: null }];

vi.mock("@/api/queries", () => ({
  useApprovalPolicies: () => ({
    isPending: false,
    isError: false,
    data: [
      { key: "normal_change", name: "Normal change", description: null, coreTypeKey: "change", changeType: "normal", isActive: true, stages, updatedAt: "" },
      { key: "typo", name: "Typo", description: null, coreTypeKey: "change", changeType: "nromal", isActive: true, stages, updatedAt: "" },
    ],
  }),
  useType: () => ({ isPending: false, isError: false, data: { coreFields: [{ path: "changeType", choices: [{ key: "normal", label: "Normal", isActive: true }] }] } }),
  useMe: () => ({ data: { permissions: [] } }),
  useGroups: () => ({ data: undefined }),
}));

describe("ApprovalPoliciesPage", () => {
  it("warns about active policies whose change type isn't in the list", async () => {
    renderWithRouter(<ApprovalPoliciesPage />);
    expect(await screen.findByText("Normal")).toBeInTheDocument();
    expect(screen.getAllByText(/can.t match this policy/)).toHaveLength(1);
    expect(screen.getByText("nromal")).toBeInTheDocument();
  });
});
