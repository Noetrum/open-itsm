import { screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { WorkItem } from "@/api/client";
import { renderWithRouter } from "@/test/renderWithRouter";
import { WorkItemsTable } from "./WorkItemsTable";

const slas = vi.hoisted(() => ({ current: { byItem: new Map<string, unknown>(), isPending: false, isError: false } }));

const types = vi.hoisted(() => ({ current: [] as unknown[] }));

vi.mock("@/api/queries", () => ({ useTypes: () => ({ data: [{ key: "incident", name: "Incident" }] }), useWorkItemSlas: () => slas.current, useTypesByKey: () => types.current, usePerson: () => ({ data: { displayName: "Priya Patel" } }) }));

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

/** The text of the item's SLA cell. */
async function slaCell() {
  const row = await screen.findByRole("row", { name: /INC-000042/ });
  const column = screen.getAllByRole("columnheader").findIndex((h) => h.textContent === "SLA");
  return within(row).getAllByRole("cell")[column]?.textContent;
}

describe("WorkItemsTable", () => {
  it("shows the time left on the SLA timer to watch", async () => {
    const timer = { kind: "Response", status: "Running", targetMinutes: 60, elapsedMinutes: 10, remainingMinutes: 50, isBreached: false, dueAt: "2026-12-01T11:00:00Z" };
    slas.current = { byItem: new Map([[item.id, { workItemId: item.id, timers: [timer] }]]), isPending: false, isError: false };
    renderWithRouter(<WorkItemsTable items={[item]} />);

    expect(await slaCell()).toBe("Response: 50m left");
  });

  it.each([
    ["no SLA", { isPending: false, isError: false }, "—"],
    ["not known yet", { isPending: true, isError: false }, ""],
    ["failed to load", { isPending: false, isError: true }, "Unavailable"],
  ])("tells apart an SLA that is missing: %s", async (_, state, text) => {
    slas.current = { byItem: new Map(), ...state };
    renderWithRouter(<WorkItemsTable items={[item]} />);

    expect(await slaCell()).toBe(text);
  });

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

  it("shows the columns asked for, in order, reading as on the item's page", async () => {
    types.current = [
      {
        key: "incident",
        coreFields: [{ path: "impact", label: "Impact", kind: "Level", choices: [], levels: [{ value: 1, label: "High" }] }],
        fields: [
          { key: "site", label: "Site", type: "Choice", choices: [{ key: "hq", label: "Head office" }] },
          { key: "owner", label: "Owner", type: "Person", choices: [] },
        ],
      },
    ];
    const filled = { ...item, itil: { ...item.itil, impact: 1 }, ext: { site: "hq", owner: "p1", old_field: "kept" } };
    renderWithRouter(<WorkItemsTable items={[filled]} columns={["requesterId", "number", "impact", "ext.site", "ext.owner", "ext.old_field", "constructor"]} />);

    await screen.findByText("INC-000042");
    expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).toEqual(["Requester", "Number", "Impact", "Site", "Owner", "old field", "constructor"]);
    expect(screen.getAllByRole("cell").map((c) => c.textContent)).toEqual(["Uma User", "INC-000042", "1 – High", "Head office", "Priya Patel", "kept", "—"]);
    types.current = [];
  });

  it("says so when there is nothing to show", async () => {
    renderWithRouter(<WorkItemsTable items={[]} />);
    expect(await screen.findByText("No work items.")).toBeInTheDocument();
  });
});
