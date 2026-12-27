import { screen, within } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { Fulfilment } from "@/api/catalog";
import { renderWithRouter } from "@/test/renderWithRouter";
import { WorkItemFulfilment } from "./WorkItemFulfilment";

const state = vi.hoisted(() => ({ data: undefined as unknown }));
vi.mock("@/api/catalog", () => ({ useFulfilment: () => ({ isError: false, data: state.data }) }));

const step = (position: number, extra: Partial<Fulfilment["steps"][number]>): Fulfilment["steps"][number] => ({
  position,
  title: `Step ${position}`,
  description: null,
  assignmentGroup: { id: "g", key: "desk", name: "Service Desk" },
  status: "Waiting",
  task: null,
  problem: null,
  startedAt: null,
  completedAt: null,
  ...extra,
});

const fulfilment = (canRead: boolean): Fulfilment => ({
  request: {
    id: "r1",
    number: "REQ000001",
    title: "New laptop",
    canRead,
    requester: { id: "p1", displayName: "Rae" },
    requestedFor: { id: "p2", displayName: "Lee" },
    businessJustification: "New starter",
    catalogRequest: { itemKey: "laptop", itemName: "New laptop", answers: [{ key: "model", label: "Model", value: "Standard", text: "Standard" }] } as unknown as NonNullable<Fulfilment["request"]>["catalogRequest"],
  },
  steps: [
    step(1, { status: "Done", task: { id: "t1", number: "TSK000001", statusLabel: "Resolved", stateCategory: "Resolved", assignee: null } }),
    step(2, { status: "Open", task: { id: "t2", number: "TSK000002", statusLabel: "New", stateCategory: "New", assignee: { id: "p3", displayName: "Ada" } } }),
    step(3, { problem: "The group doesn't exist." }),
  ],
});

describe("WorkItemFulfilment", () => {
  beforeEach(() => {
    state.data = fulfilment(true);
  });

  it("lists a request's tasks with how far they are", async () => {
    await renderWithRouter(<WorkItemFulfilment workItemId="r1" />);
    expect(await screen.findByText("1 of 3 done")).toBeInTheDocument();
    const [first, second, third] = screen.getAllByRole("listitem") as [HTMLElement, HTMLElement, HTMLElement];
    expect(within(first).getByRole("link", { name: "TSK000001" })).toHaveAttribute("href", "/work-items/t1");
    expect(within(second).getByText("Service Desk · Ada")).toBeInTheDocument();
    expect(within(third).getByText(/The group doesn't exist/)).toBeInTheDocument();
    expect(screen.queryByText("Model")).not.toBeInTheDocument();
  });

  it("shows a task what was asked for, linking the request only to those who can open it", async () => {
    state.data = fulfilment(false);
    await renderWithRouter(<WorkItemFulfilment workItemId="t2" />);
    expect(await screen.findByText("Requested by Rae for Lee")).toBeInTheDocument();
    expect(screen.getByText("Standard")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "REQ000001" })).not.toBeInTheDocument();
    expect(screen.getAllByRole("listitem")[1]).toHaveAttribute("aria-current", "step");
  });

  it("keeps routing and problems out of the portal", async () => {
    await renderWithRouter(<WorkItemFulfilment workItemId="r1" portal />);
    expect(await screen.findByText("In progress")).toBeInTheDocument();
    expect(screen.queryByText(/Service Desk|doesn't exist/)).not.toBeInTheDocument();
    expect(screen.queryByRole("link")).not.toBeInTheDocument();
  });

  it("shows nothing for a task of its own", async () => {
    state.data = { request: null, steps: [] };
    await renderWithRouter(<WorkItemFulfilment workItemId="t9" />);
    expect(screen.queryByText("Tasks")).not.toBeInTheDocument();
  });
});
