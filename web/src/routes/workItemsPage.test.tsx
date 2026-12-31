import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import * as confirms from "@/components/ui/confirm";
import { WorkItemsPage } from "@/routes/WorkItemsPage";
import { renderWithRouter } from "@/test/renderWithRouter";
import { lastListSearch, type ListSearch } from "@/workItems/listSearch";

const me = "0190f000-0000-7000-8000-000000000001";
const mine = JSON.stringify({ and: [{ "==": [{ var: "stateCategory" }, "Active"] }, { "==": [{ var: "assigneeId" }, me] }] });
const custom = JSON.stringify({ "==": [{ var: "title" }, "Printer"] });

const state = vi.hoisted(() => ({
  listed: [] as [string | undefined, string | undefined][],
  items: [] as object[],
  sorts: [] as (string | undefined)[],
  save: vi.fn(),
  remove: vi.fn(),
  exported: vi.fn(),
  columns: null as string[] | null,
  defaultColumns: null as string[] | null,
  chose: vi.fn(),
}));

vi.mock("@/api/queries", () => ({
  exportWorkItems: state.exported,
  useMe: () => ({ data: undefined }),
  useMyWorkItemCommands: () => ({ data: undefined }),
  useWorkItemSlas: () => ({ byItem: new Map(), isPending: false, isError: false }),
  useTypes: () => ({ isPending: false, isError: false, data: [{ key: "incident", name: "Incident", family: "WorkItem", parentKey: "work_item", isAbstract: false, isCore: true }] }),
  useType: () => ({ isPending: false, isError: false, data: { name: "Incident", lifecycle: null, coreFields: [], fields: [] } }),
  useTypesByKey: () => [{ key: "incident", coreFields: [], fields: [{ key: "site", label: "Site", type: "Text", choices: [] }] }],
  useListColumns: () => ({ data: { workItems: state.columns, configurationItems: null, defaults: { workItems: state.defaultColumns, configurationItems: null } } }),
  useChooseListColumns: () => ({ mutate: state.chose, error: null }),
  useGroups: () => ({ isPending: true }),
  usePerson: () => ({ data: undefined }),
  usePeopleSearch: () => ({ data: undefined }),
  useMyPerson: () => ({ isPending: false, data: { id: me } }),
  useSavedViews: () => ({
    data: [
      { id: "v1", name: "My active", filter: mine, search: "vpn", sort: null, groupBy: null, updatedAt: "" },
      { id: "v2", name: "From the API", filter: custom, search: null, sort: null, groupBy: null, updatedAt: "" },
      { id: "v3", name: "By team", filter: mine, search: null, sort: "priority", groupBy: "assignmentGroupId", updatedAt: "" },
      { id: "v5", name: "Sites", filter: "true", search: null, sort: null, groupBy: null, columns: ["number", "ext.site"], updatedAt: "" },
      { id: "v4", name: "From a newer server", filter: mine, search: null, sort: "weather", groupBy: "mood", updatedAt: "" },
    ],
  }),
  useSaveView: () => ({ mutate: state.save, reset: vi.fn(), isPending: false, error: null }),
  useDeleteView: () => ({ mutate: state.remove, reset: vi.fn(), isPending: false, error: null }),
  useWorkItemGroups: () => ({ isPending: false, isError: false, data: { total: 0, groupCount: 0, groups: [] } }),
  useWorkItems: (filter: string | undefined, q: string | undefined, options?: { sort?: string }) => {
    state.sorts.push(options?.sort);
    state.listed.push([filter, q]);
    return { isPending: false, isError: false, data: { pages: [{ items: state.items }] }, hasNextPage: false };
  },
}));

/** The page with its address kept in state, and a button standing in for a link that clears it. */
function Page({ initial = {} }: { initial?: ListSearch }) {
  const [search, setSearch] = useState(initial);
  return (
    <>
      <button onClick={() => setSearch({})}>Fresh list</button>
      <output>{JSON.stringify(search)}</output>
      <WorkItemsPage search={search} onSearchChange={setSearch} />
    </>
  );
}
const address = () => JSON.parse(screen.getByRole("status").textContent) as ListSearch;

const lastListed = () => state.listed.at(-1);

describe("WorkItemsPage views", () => {
  beforeEach(() => {
    state.listed.length = 0;
    state.items = [];
    state.save.mockReset();
    state.remove.mockReset();
  });

  it("applies a saved view's criteria and search, and offers to update it once changed", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.selectOptions(await screen.findByLabelText("View"), "v1");

    expect(screen.getByLabelText("State")).toHaveValue("Active");
    expect(screen.getByLabelText("Assigned to")).toHaveValue("me");
    expect(screen.getByRole("searchbox")).toHaveValue("vpn");
    expect(lastListed()).toEqual([mine, "vpn"]);
    expect(screen.queryByRole("button", { name: /Update/ })).not.toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText("Priority"), "1");
    await user.click(screen.getByRole("button", { name: 'Update "My active"' }));
    const [{ id, body }] = state.save.mock.calls[0] as [{ id: string; body: { name: string; filter: string; search: string } }];
    expect(id).toBe("v1");
    expect(body.name).toBe("My active");
    expect(body.search).toBe("vpn");
    expect(JSON.parse(body.filter).and).toContainEqual({ "==": [{ var: "priority" }, 1] });
  });

  it("opens a view the simple filters can't show in advanced search, and clears it on the way back", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.selectOptions(await screen.findByLabelText("View"), "v2");

    expect(lastListed()).toEqual([custom, undefined]);
    expect(screen.queryByLabelText("State")).not.toBeInTheDocument();
    expect(screen.getByLabelText("Condition 1 field")).toHaveValue("title");
    expect(screen.getByLabelText("Condition 1 value")).toHaveValue("Printer");

    await user.click(screen.getByRole("button", { name: "Simple filters" }));
    expect(lastListed()).toEqual([undefined, undefined]);
    expect(screen.getByLabelText("State")).toHaveValue("");
  });

  it("carries the simple filters into advanced search, runs it on request and saves what ran", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.selectOptions(await screen.findByLabelText("Type"), "incident");
    await user.selectOptions(screen.getByLabelText("Priority"), "1");
    await user.click(screen.getByRole("button", { name: "Advanced search" }));
    expect(screen.getByLabelText("Work item type")).toHaveValue("incident");
    expect(screen.getByLabelText("Condition 1 value")).toHaveValue("1");

    const before = lastListed();
    await user.click(screen.getByRole("button", { name: "Add condition" }));
    await user.type(screen.getByLabelText("Condition 2 value"), "vpn");
    expect(lastListed()).toEqual(before);
    await user.click(screen.getByRole("button", { name: "Run search" }));

    const ran = JSON.stringify({ and: [{ "==": [{ var: "coreTypeKey" }, "incident"] }, { "==": [{ var: "priority" }, 1] }, { contains: [{ var: "title" }, "vpn"] }] });
    expect(lastListed()).toEqual([ran, undefined]);
    await user.click(screen.getByRole("button", { name: "View options" }));
    await user.click(screen.getByRole("button", { name: "Save as view" }));
    await user.type(screen.getByLabelText("View name"), "Urgent VPN");
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(state.save).toHaveBeenCalledWith({ body: { name: "Urgent VPN", filter: ran, search: null, sort: null, groupBy: null, columns: null } }, expect.anything());
  });

  it("saves the current criteria as a new named view", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.selectOptions(await screen.findByLabelText("Assigned to"), "unassigned");
    await user.click(screen.getByRole("button", { name: "View options" }));
    await user.click(screen.getByRole("button", { name: "Save as view" }));
    await user.type(screen.getByLabelText("View name"), "  Unassigned  ");
    await user.click(screen.getByRole("button", { name: "Save" }));

    expect(state.save).toHaveBeenCalledWith(
      { body: { name: "Unassigned", filter: JSON.stringify({ "==": [{ var: "assigneeId" }, null] }), search: null, sort: null, groupBy: null, columns: null } },
      expect.anything(),
    );
  });

  it("brings back a view's order and grouping, and offers to save a change to them", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.selectOptions(await screen.findByLabelText("View"), "v3");
    expect(address()).toEqual({ view: "v3", filter: mine, sort: "priority", group: "assignmentGroupId" });
    expect(screen.queryByRole("button", { name: /^Update/ })).not.toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText("Group by"), "status");
    await user.click(screen.getByRole("button", { name: 'Update "By team"' }));
    expect(state.save).toHaveBeenCalledWith({ id: "v3", body: { name: "By team", filter: mine, search: null, sort: "priority", groupBy: "status", columns: null } });

    await user.selectOptions(screen.getByLabelText("View"), "v4");
    expect(address()).toEqual({ view: "v4", filter: mine });
    await user.selectOptions(screen.getByLabelText("View"), "");
    expect(address()).toEqual({});
  });

  it("deletes the selected view", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.selectOptions(await screen.findByLabelText("View"), "v1");
    const ask = vi.spyOn(confirms, "confirmAction").mockResolvedValueOnce(false).mockResolvedValueOnce(true);
    for (let i = 0; i < 2; i++) {
      expect(state.remove).not.toHaveBeenCalled();
      await user.click(screen.getByRole("button", { name: "View options" }));
      await user.click(screen.getByRole("button", { name: "Delete view" }));
    }
    expect(ask).toHaveBeenCalledTimes(2);
    expect(state.remove).toHaveBeenCalledWith("v1", expect.anything());
  });

  it("shows what narrows the list, to take off one by one or together", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page initial={{ filter: mine, q: "vpn" }} />);
    await user.click(await screen.findByRole("button", { name: "Remove filter State: Active" }));
    expect(screen.getByLabelText("State")).toHaveValue("");
    expect(lastListed()).toEqual([JSON.stringify({ "==": [{ var: "assigneeId" }, me] }), "vpn"]);
    await user.click(screen.getByRole("button", { name: "Clear all" }));
    expect(address()).toEqual({});
    expect(screen.getByRole("searchbox")).toHaveValue("");
    expect(screen.queryByRole("group", { name: "Active filters" })).not.toBeInTheDocument();
  });

  it("exports the list as filtered now, and says why an export was refused", async () => {
    state.exported.mockRejectedValueOnce(new Error("More than 5000 work items match. Narrow the filter to export them."));
    await renderWithRouter(<Page />);
    await userEvent.click(await screen.findByRole("button", { name: "Export CSV" }));
    expect(state.exported).toHaveBeenCalledWith(state.listed.at(-1)?.[0], undefined, undefined);
    expect(await screen.findByRole("alert")).toHaveTextContent("Narrow the filter");
  });

  it("shows what its address says, and remembers it for the way back from a work item", async () => {
    const initial = { filter: mine, q: "vpn", sort: "-priority" };
    await renderWithRouter(<Page initial={initial} />);
    expect(await screen.findByLabelText("State")).toHaveValue("Active");
    expect(screen.getByRole("searchbox")).toHaveValue("vpn");
    expect(lastListed()).toEqual([mine, "vpn"]);
    expect(state.sorts.at(-1)).toBe("-priority");
    expect(lastListSearch()).toEqual(initial);
  });

  it("keeps its address short, and starts afresh when that's cleared from outside", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page initial={{ filter: custom }} />);
    await user.clear(await screen.findByLabelText("Condition 1 value"));
    await user.type(screen.getByLabelText("Condition 1 value"), "Scanner");
    const run = screen.getByRole("button", { name: "Run search" });
    await user.click(run);
    // The builder it ran from stays, focus included.
    expect(run).toHaveFocus();
    expect(address()).toEqual({ filter: JSON.stringify({ "==": [{ var: "title" }, "Scanner"] }) });

    await user.type(screen.getByRole("searchbox"), "tray{Enter}");
    expect(address().q).toBe("tray");
    expect(screen.getByRole("searchbox")).toHaveFocus();
    await user.click(screen.getByRole("button", { name: "Fresh list" }));
    expect(screen.getByRole("searchbox")).toHaveValue("");
    expect(screen.getByLabelText("State")).toHaveValue("");
    expect(address()).toEqual({});
  });

  it("sorts by a column, then the other way round", async () => {
    state.items = [{ id: "w1", number: "INC-1", typeKey: "incident", title: "Printer", statusLabel: "New", stateCategory: "New", priority: 3, updatedAt: "2026-12-01T00:00:00Z" }];
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    const updated = await screen.findByRole("button", { name: "Updated" });
    await user.click(updated);
    expect(state.sorts.at(-1)).toBe("-updatedAt");
    await user.click(updated);
    expect(state.sorts.at(-1)).toBe("updatedAt");
    expect(screen.getByRole("columnheader", { name: "Updated" })).toHaveAttribute("aria-sort", "ascending");
    expect(screen.queryByRole("button", { name: "Status" })).not.toBeInTheDocument();
  });
});

describe("WorkItemsPage columns", () => {
  beforeEach(() => {
    state.items = [];
    state.columns = ["title", "number", "priority"];
    state.chose.mockReset();
    state.save.mockReset();
  });
  const shown = () => within(screen.getByRole("list", { name: "Columns shown" })).getAllByRole("listitem").map((item) => item.textContent);

  it("lets people add, move and remove their own columns", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.click(await screen.findByRole("button", { name: "Columns" }));
    expect(shown()).toEqual(["Title", "Number", "Priority"]);
    // The number is the link to the item.
    expect(screen.getByRole("button", { name: "Remove Number" })).toBeDisabled();

    await user.click(screen.getByRole("button", { name: "Move Number up" }));
    expect(state.chose).toHaveBeenLastCalledWith({ list: "WorkItems", columns: ["number", "title", "priority"] });
    await user.click(screen.getByRole("button", { name: "Remove Priority" }));
    expect(state.chose).toHaveBeenLastCalledWith({ list: "WorkItems", columns: ["title", "number"] });
    await user.selectOptions(screen.getByLabelText("Add a column"), "Site");
    expect(state.chose).toHaveBeenLastCalledWith({ list: "WorkItems", columns: ["title", "number", "priority", "ext.site"] });
    await user.click(screen.getByRole("button", { name: "Reset columns" }));
    expect(state.chose).toHaveBeenLastCalledWith({ list: "WorkItems", columns: null });
  });

  it("shows a view's own columns, and keeps changes to them by updating the view", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.selectOptions(await screen.findByLabelText("View"), "v5");
    expect(address().columns).toBe("number,ext.site");
    expect(screen.queryByRole("button", { name: /^Update "/ })).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Columns" }));
    expect(shown()).toEqual(["Number", "Site"]);
    await user.click(screen.getByRole("button", { name: "Move Site up" }));
    expect(shown()).toEqual(["Site", "Number"]);
    expect(screen.getByRole("button", { name: "Move Site up" })).toHaveFocus();
    expect(state.chose).not.toHaveBeenCalled();
    await user.click(screen.getByRole("button", { name: 'Update "Sites"' }));
    expect(state.save).toHaveBeenCalledWith({ id: "v5", body: expect.objectContaining({ columns: ["ext.site", "number"] }) as unknown });

    await user.selectOptions(screen.getByLabelText("View"), "");
    expect(address().columns).toBeUndefined();
  });
});
