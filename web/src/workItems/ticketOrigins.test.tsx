import { screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithRouter } from "@/test/renderWithRouter";
import { WorkItemAutomation } from "./WorkItemAutomation";
import { WorkItemExternalRefs } from "./WorkItemExternalRefs";

const state = vi.hoisted(() => ({ refs: [] as object[], runs: [] as object[], filter: undefined as unknown }));

vi.mock("@/api/queries", () => ({
  useExternalRefs: () => ({ data: state.refs }),
  useAutomationRuns: (filter: unknown) => ((state.filter = filter), { isPending: false, isError: false, hasNextPage: false, data: { pages: [{ items: state.runs }] } }),
}));

beforeEach(() => {
  state.refs = [];
  state.runs = [];
});

describe("WorkItemExternalRefs", () => {
  it("shows integrations' ids, not those of emails", async () => {
    state.refs = [
      { source: "client:monitoring", externalId: "alert:disk-7", createdAt: "2027-01-01T00:00:00Z" },
      { source: "email:desk", externalId: "message-1", createdAt: "2027-01-01T00:00:00Z" },
    ];
    renderWithRouter(<WorkItemExternalRefs workItemId="w1" />);
    expect(await screen.findByText("alert:disk-7")).toBeInTheDocument();
    expect(screen.getByText("monitoring")).toBeInTheDocument();
    expect(screen.queryByText("message-1")).not.toBeInTheDocument();
  });
});

describe("WorkItemAutomation", () => {
  it("shows what each rule did on this ticket", async () => {
    state.runs = [{ id: "r1", ruleKey: "notify_lead", status: "Failed", detail: "No such group.", startedAt: "2027-01-01T00:00:00Z" }];
    renderWithRouter(<WorkItemAutomation workItemId="w1" />);
    expect(await screen.findByRole("link", { name: "notify_lead" })).toHaveAttribute("href", "/automation/notify_lead");
    expect(screen.getByText("Failed")).toBeInTheDocument();
    expect(screen.getByText("No such group.")).toBeInTheDocument();
    expect(state.filter).toEqual({ workItemId: "w1" });
  });

  it("says when no rule ran", async () => {
    renderWithRouter(<WorkItemAutomation workItemId="w1" />);
    expect(await screen.findByText("No rule has run on this ticket.")).toBeInTheDocument();
  });
});
