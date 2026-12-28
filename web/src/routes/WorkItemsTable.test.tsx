import { screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { WorkItem } from "@/api/client";
import { renderWithRouter } from "@/test/renderWithRouter";
import { WorkItemsTable } from "./WorkItemsTable";

vi.mock("@/api/queries", () => ({ useTypes: () => ({ data: [{ key: "incident", name: "Incident" }] }) }));

const item: WorkItem = {
  id: "0190f0a0-0000-7000-8000-000000000001",
  number: "INC-000042",
  typeKey: "incident",
  coreTypeKey: "incident",
  title: "<img src=x onerror=alert(1)>",
  description: null,
  status: "in_progress",
  statusLabel: "In progress",
  stateCategory: "Active",
  priority: 2,
  requester: { id: "0190f0a0-0000-7000-8000-0000000000aa", displayName: "Uma User" },
  createdBy: { id: "0190f0a0-0000-7000-8000-0000000000aa", displayName: "Uma User" },
  assignmentGroup: { id: "0190f0a0-0000-7000-8000-0000000000bb", key: "service_desk", name: "Service Desk" },
  assignee: null,
  createdAt: "2026-12-01T10:00:00Z",
  updatedAt: "2026-12-01T11:00:00Z",
  resolvedAt: null,
  closedAt: null,
  ext: {},
  itil: {
    category: null,
    subcategory: null,
    channel: null,
    severity: null,
    impact: null,
    urgency: null,
    majorIncident: null,
    resolutionCode: null,
    resolutionNotes: null,
    requestedFor: null,
    dueAt: null,
    rootCause: null,
    workaround: null,
    knownError: null,
    changeType: null,
    risk: null,
    plannedStartAt: null,
    plannedEndAt: null,
    implementationPlan: null,
    backoutPlan: null,
    testPlan: null,
    businessJustification: null,
  },
};

describe("WorkItemsTable", () => {
  it("renders one row per work item, with titles as text", async () => {
    renderWithRouter(<WorkItemsTable items={[item]} />);

    const number = await screen.findByText("INC-000042");
    expect(number.closest("a")).toHaveAttribute("href", `/work-items/${item.id}`);
    const row = number.closest("tr");
    expect(row).not.toBeNull();
    const cells = within(row as HTMLElement);
    expect(cells.getByText("<img src=x onerror=alert(1)>")).toBeInTheDocument();
    expect(cells.getByText("Incident")).toBeInTheDocument();
    expect(cells.getByText("Service Desk")).toBeInTheDocument();
    expect(cells.getByText("In progress")).toHaveAttribute("data-tone", "accent");
    expect(cells.getByText("P2")).toHaveAttribute("data-tone", "caution");
    expect(document.querySelector("img")).toBeNull();
  });

  it("says so when there is nothing to show", async () => {
    renderWithRouter(<WorkItemsTable items={[]} />);
    expect(await screen.findByText("No work items.")).toBeInTheDocument();
  });
});
