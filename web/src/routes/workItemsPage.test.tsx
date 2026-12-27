import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { WorkItemsPage } from "@/routes/WorkItemsPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const me = "0190f000-0000-7000-8000-000000000001";
const mine = JSON.stringify({ and: [{ "==": [{ var: "stateCategory" }, "Active"] }, { "==": [{ var: "assigneeId" }, me] }] });
const custom = JSON.stringify({ "==": [{ var: "title" }, "Printer"] });

const state = vi.hoisted(() => ({
  listed: [] as [string | undefined, string | undefined][],
  save: vi.fn(),
  remove: vi.fn(),
  exported: vi.fn(),
}));

vi.mock("@/api/queries", () => ({
  exportWorkItems: state.exported,
  useMe: () => ({ data: undefined }),
  useTypes: () => ({ isPending: false, isError: false, data: [{ key: "incident", name: "Incident", family: "WorkItem", parentKey: "work_item", isAbstract: false, isCore: true }] }),
  useType: () => ({ isPending: false, isError: false, data: { name: "Incident", lifecycle: null, coreFields: [], fields: [] } }),
  useGroups: () => ({ isPending: true }),
  usePerson: () => ({ data: undefined }),
  usePeopleSearch: () => ({ data: undefined }),
  useMyPerson: () => ({ data: { id: me } }),
  useSavedViews: () => ({
    data: [
      { id: "v1", name: "My active", filter: mine, search: "vpn", updatedAt: "" },
      { id: "v2", name: "From the API", filter: custom, search: null, updatedAt: "" },
    ],
  }),
  useSaveView: () => ({ mutate: state.save, reset: vi.fn(), isPending: false, error: null }),
  useDeleteView: () => ({ mutate: state.remove, reset: vi.fn(), isPending: false, error: null }),
  useWorkItems: (filter: string | undefined, q: string | undefined) => {
    state.listed.push([filter, q]);
    return { isPending: false, isError: false, data: { pages: [{ items: [] }] }, hasNextPage: false };
  },
}));

const lastListed = () => state.listed.at(-1);

describe("WorkItemsPage views", () => {
  beforeEach(() => {
    state.listed.length = 0;
    state.save.mockReset();
    state.remove.mockReset();
  });

  it("applies a saved view's criteria and search, and offers to update it once changed", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<WorkItemsPage />);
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
    await renderWithRouter(<WorkItemsPage />);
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
    await renderWithRouter(<WorkItemsPage />);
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
    await user.click(screen.getByRole("button", { name: "Save as view" }));
    await user.type(screen.getByLabelText("View name"), "Urgent VPN");
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(state.save).toHaveBeenCalledWith({ body: { name: "Urgent VPN", filter: ran, search: null } }, expect.anything());
  });

  it("saves the current criteria as a new named view", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<WorkItemsPage />);
    await user.selectOptions(await screen.findByLabelText("Assigned to"), "unassigned");
    await user.click(screen.getByRole("button", { name: "Save as view" }));
    await user.type(screen.getByLabelText("View name"), "  Unassigned  ");
    await user.click(screen.getByRole("button", { name: "Save" }));

    expect(state.save).toHaveBeenCalledWith(
      { body: { name: "Unassigned", filter: JSON.stringify({ "==": [{ var: "assigneeId" }, null] }), search: null } },
      expect.anything(),
    );
  });

  it("deletes the selected view", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<WorkItemsPage />);
    await user.selectOptions(await screen.findByLabelText("View"), "v1");
    await user.click(screen.getByRole("button", { name: "Delete view" }));
    expect(state.remove).toHaveBeenCalledWith("v1", expect.anything());
  });

  it("exports the list as filtered now, and says why an export was refused", async () => {
    state.exported.mockRejectedValueOnce(new Error("More than 5000 work items match. Narrow the filter to export them."));
    await renderWithRouter(<WorkItemsPage />);
    await userEvent.click(await screen.findByRole("button", { name: "Export CSV" }));
    expect(state.exported).toHaveBeenCalledWith(state.listed.at(-1)?.[0], undefined);
    expect(await screen.findByRole("alert")).toHaveTextContent("Narrow the filter");
  });
});
