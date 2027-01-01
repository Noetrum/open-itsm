import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { loadLanguage } from "@/i18n/i18n";
import { renderWithRouter } from "@/test/renderWithRouter";
import { GroupedWorkItems } from "./GroupedWorkItems";
import { rememberOpenGroups } from "./listSearch";

const filterOf = (id: string | null) => JSON.stringify({ "==": [{ var: "assigneeId" }, id] });
const row = (n: number) => ({ id: `w${n}`, number: `INC-${n}`, typeKey: "incident", title: `Ticket ${n}`, statusLabel: "New", stateCategory: "New", priority: 3, updatedAt: "2026-12-01T10:00:00Z" });

const state = vi.hoisted(() => ({ listed: [] as (string | undefined)[], groupCount: 2 }));

vi.mock("@/api/queries", () => ({
  useTypes: () => ({ data: [] }),
  useTypesByKey: () => [],
  useWorkItemSlas: () => ({ byItem: new Map(), isPending: false, isError: false }),
  useWorkItemGroups: () => ({
    isPending: false,
    isError: false,
    data: {
      by: "assigneeId",
      total: 3,
      groupCount: state.groupCount,
      groups: [
        { value: null, label: "Unassigned", count: 2, stateCategory: null, filter: filterOf(null) },
        { value: "ann", label: "Ann", count: 1, stateCategory: null, filter: filterOf("ann") },
      ],
    },
  }),
  useWorkItems: (filter: string | undefined) => {
    state.listed.push(filter);
    return { isPending: false, isError: false, data: { pages: [{ items: filter?.includes("ann") ? [row(3)] : [row(1), row(2)] }] }, hasNextPage: false };
  },
}));

function List({ filter }: { filter?: string }) {
  const [ids, setIds] = useState<ReadonlySet<string>>(new Set());
  return (
    <>
      <output>{[...ids].join(",")}</output>
      <GroupedWorkItems by="assigneeId" filter={filter} search={undefined} onSort={vi.fn()} selection={{ ids, onChange: setIds }} />
    </>
  );
}

describe("GroupedWorkItems", () => {
  beforeEach(() => {
    state.listed.length = 0;
    state.groupCount = 2;
    rememberOpenGroups({ on: "", values: new Set() });
  });

  it("loads a group's items when it's opened, within the list's own filter", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<List filter="true" />);
    expect(await screen.findByText("3 work items in 2 groups.")).toBeInTheDocument();
    expect(state.listed).toEqual([]);

    const ann = screen.getByRole("button", { name: /Ann 1 work item$/ });
    expect(ann).toHaveAttribute("aria-expanded", "false");
    await user.click(ann);
    expect(screen.getByRole("link", { name: "INC-3" })).toBeInTheDocument();
    expect(JSON.parse(state.listed.at(-1) ?? "")).toEqual({ and: [true, { "==": [{ var: "assigneeId" }, "ann"] }] });
    expect(screen.queryByRole("link", { name: "INC-1" })).not.toBeInTheDocument();
  });

  it("names the group without a value in the chosen language, and people as they are", async () => {
    await loadLanguage("de");
    try {
      await renderWithRouter(<List />);
      expect(await screen.findByText("3 Tickets in 2 Gruppen.")).toBeInTheDocument();
      expect(screen.getByRole("button", { name: /Nicht zugewiesen 2 Tickets$/ })).toBeInTheDocument();
      expect(screen.getByRole("button", { name: /Ann 1 Ticket$/ })).toBeInTheDocument();
    } finally {
      await loadLanguage("en");
    }
  });

  it("ticks one group without losing the ticks in another", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<List />);
    await user.click(await screen.findByRole("button", { name: /Unassigned/ }));
    await user.click(screen.getByRole("button", { name: /Ann/ }));
    await user.click(screen.getByLabelText("Select every work item shown in Unassigned"));
    await user.click(screen.getByLabelText("Select every work item shown in Ann"));
    expect(screen.getByRole("status")).toHaveTextContent("w1,w2,w3");
    await user.click(screen.getByLabelText("Select every work item shown in Unassigned"));
    expect(screen.getByRole("status")).toHaveTextContent("w3");
  });

  it("finds the same groups open when the same list is shown again, but not on another list", async () => {
    const user = userEvent.setup();
    const first = await renderWithRouter(<List />);
    await user.click(await screen.findByRole("button", { name: /Ann/ }));
    first.unmount();
    const second = await renderWithRouter(<List />);
    expect(within(await screen.findByRole("table")).getByText("INC-3")).toBeInTheDocument();
    second.unmount();
    await renderWithRouter(<List filter="true" />);
    expect(await screen.findByRole("button", { name: /Ann/ })).toHaveAttribute("aria-expanded", "false");
  });

  it("says when only the largest groups are shown", async () => {
    state.groupCount = 140;
    await renderWithRouter(<List />);
    expect(await screen.findByText(/in 140 groups\. The 2 largest are shown/)).toBeInTheDocument();
  });
});
