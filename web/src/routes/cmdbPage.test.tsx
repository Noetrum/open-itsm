import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { CiListQuery } from "@/api/queries";
import { readCiListSearch, toAdvanced, type CiListSearch } from "@/cmdb/ciListSearch";
import { CmdbPage } from "@/routes/CmdbPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({
  queries: [] as CiListQuery[],
  permissions: ["cmdb.read"],
  previewed: vi.fn(),
  ran: vi.fn(),
  columns: null as string[] | null,
  defaultColumns: null as string[] | null,
  chose: vi.fn(),
}));

const ciType = (key: string, name: string, parentKey: string | null) => ({ key, name, description: null, family: "ConfigurationItem" as const, parentKey, isAbstract: false, isCore: true });
const types = [ciType("computer", "Computer", null), ciType("server", "Server", "computer"), { ...ciType("incident", "Incident", null), family: "WorkItem" as const }];

vi.mock("@/api/queries", async () => {
  const { useMutation } = await import("@tanstack/react-query");
  const preview = { total: 2, items: [{ id: "ci-1", name: "web-01", typeKey: "server", isSynced: true }], otherType: 0, notAllowed: 1 };
  const result = { applied: 0, skipped: 1, items: [{ id: "ci-1", name: "web-01", outcome: "Skipped", reason: "Rack is unknown." }] };
  return {
    useMyCiCommands: () => ({ data: [{ key: "retire", typeKey: "server", name: "Retire", patch: { status: "Retired" }, roles: [] }] }),
    usePreviewCiCommand: () => useMutation({ mutationFn: (args: unknown) => (state.previewed(args), Promise.resolve(preview)) }),
    usePreviewCiBulkUpdate: () => useMutation({ mutationFn: (args: unknown) => (state.previewed(args), Promise.resolve(preview)) }),
    useCiBulkRuns: () => ({ data: [], isError: false }),
    useUndoCiBulkRun: () => useMutation({ mutationFn: () => Promise.resolve(result) }),
    useBulkUpdateCis: () => useMutation({ mutationFn: (args: unknown) => (state.ran(args), Promise.resolve(result)) }),
    useRunCiCommandOnMany: () => useMutation({ mutationFn: (args: unknown) => (state.ran(args), Promise.resolve(result)) }),
    useMe: () => ({ data: { permissions: state.permissions.map((permission) => ({ permission })) } }),
    useMyPerson: () => ({ data: undefined }),
    useTypesByKey: (keys: string[]) => (keys.length > 0 ? [{ key: "server", coreFields: [], fields: [{ key: "rack", label: "Rack", type: "Text", choices: [] }] }] : []),
    useListColumns: () => ({ data: { workItems: null, configurationItems: state.columns, defaults: { workItems: null, configurationItems: state.defaultColumns } } }),
    useChooseListColumns: () => ({ mutate: state.chose, error: null }),
    useGroups: () => ({ isPending: true }),
    useTypes: () => ({ isPending: false, isError: false, data: types }),
    useType: () => ({ isPending: false, isError: false, data: { family: "ConfigurationItem", lifecycle: null, coreFields: [], fields: [{ key: "ram_gb", label: "Memory (GB)", type: "WholeNumber", options: [], choices: [], maxLength: null }] } }),
    useConfigurationItems: (query: CiListQuery) => {
      state.queries.push(query);
      const items = [
        { id: "ci-1", typeKey: "server", name: "web-01", status: "Active", updatedAt: "2026-12-01T00:00:00Z", lastSeenAt: "2026-12-20T00:00:00Z", ownerGroup: { id: "g1", name: "Network" }, ext: { rack: "B4" } },
        { id: "ci-2", typeKey: "server", name: "hand-made", status: "Active", updatedAt: "2026-12-01T00:00:00Z", lastSeenAt: null, ownerGroup: null, ext: {} },
      ];
      return { isPending: false, isError: false, data: { pages: [{ items }] }, hasNextPage: false };
    },
  };
});

const changed = vi.fn<(search: CiListSearch) => void>();

function Page({ initial = {} }: { initial?: CiListSearch }) {
  const [search, setSearch] = useState(initial);
  const [client] = useState(() => new QueryClient());
  return (
    <QueryClientProvider client={client}>
      <CmdbPage
        search={search}
        onSearchChange={(next) => {
          changed(next);
          setSearch(next);
        }}
      />
    </QueryClientProvider>
  );
}

const lastFilter = () => JSON.parse(state.queries.at(-1)?.filter ?? "null") as unknown;
const servers = { "==": [{ var: "typeKey" }, "server"] };

describe("CmdbPage columns", () => {
  it("shows an administrator's columns until the person chooses their own", async () => {
    state.defaultColumns = ["name", "ownerGroupId"];
    const { unmount } = await renderWithRouter(<Page />);
    expect((await screen.findAllByRole("columnheader")).map((h) => h.textContent)).toEqual(["Name", "Support group"]);
    unmount();
    state.columns = ["name", "status"];
    await renderWithRouter(<Page />);
    expect((await screen.findAllByRole("columnheader")).map((h) => h.textContent)).toEqual(["Name", "Status"]);
    state.columns = null;
    state.defaultColumns = null;
  });

  it("shows the person's own columns, and saves a change", async () => {
    state.columns = ["name", "ownerGroupId", "ext.rack"];
    await renderWithRouter(<Page />);
    const row = (await screen.findByRole("link", { name: "web-01" })).closest("tr") as HTMLElement;
    expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).toEqual(["Name", "Support group", "Rack"]);
    expect(within(row).getAllByRole("cell").map((c) => c.textContent)).toEqual(["web-01", "Network", "B4"]);

    await userEvent.click(screen.getByRole("button", { name: "Columns" }));
    await userEvent.click(screen.getByRole("button", { name: "Remove Support group" }));
    expect(state.chose).toHaveBeenCalledWith({ list: "ConfigurationItems", columns: ["name", "ext.rack"] });
    state.columns = null;
  });
});

describe("CmdbPage", () => {
  beforeEach(() => {
    state.queries.length = 0;
    changed.mockReset();
  });

  it("shows when synced items were last seen and filters to stale ones", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page />);

    const manual = await screen.findByRole("row", { name: /hand-made/ });
    expect(manual).toHaveTextContent("—");
    expect(screen.getByRole("row", { name: /web-01/ })).not.toHaveTextContent("—");
    expect(state.queries.at(-1)?.notSeenForDays).toBeUndefined();

    await user.selectOptions(screen.getByLabelText("Last synced"), "Not seen for 30 days");
    expect(state.queries.at(-1)?.notSeenForDays).toBe(30);
  });

  it("filters to items that expire soon, as reminders link to", async () => {
    await renderWithRouter(<Page initial={{ expiring: true }} />);
    const filter = await screen.findByLabelText("Expiring soon");
    expect(filter).toBeChecked();
    expect(state.queries.at(-1)?.expiring).toBe(true);
    await userEvent.click(filter);
    expect(changed).toHaveBeenCalledExactlyOnceWith({});
  });

  it("carries the simple filters into advanced search and searches a type's own fields", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page initial={{ type: "server", status: "Active", q: "web" }} />);
    await user.click(await screen.findByRole("button", { name: "Advanced search" }));
    expect(lastFilter()).toEqual({ and: [servers, { "==": [{ var: "status" }, "Active"] }] });
    expect(state.queries.at(-1)).toMatchObject({ q: "web", type: undefined, status: undefined });
    expect(screen.queryByLabelText("Last synced")).not.toBeInTheDocument();
    expect(screen.getByLabelText("Configuration item type")).toHaveValue("server");
    expect(screen.queryByRole("option", { name: "Incident" })).not.toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText("Condition 1 field"), "ext.ram_gb");
    await user.selectOptions(screen.getByLabelText("Condition 1 operator"), ">=");
    await user.type(screen.getByLabelText("Condition 1 value"), "64");
    await user.click(screen.getByRole("button", { name: "Run search" }));
    expect(lastFilter()).toEqual({ and: [servers, { ">=": [{ var: "ext.ram_gb" }, 64] }] });

    await user.click(screen.getByRole("button", { name: "Simple filters" }));
    expect(state.queries.at(-1)?.filter).toBeUndefined();
    expect(screen.getByLabelText("Type")).toHaveValue("");
  });
});

describe("running a command on configuration items", () => {
  beforeEach(() => {
    state.previewed.mockClear();
    state.ran.mockClear();
    state.permissions = ["cmdb.read", "cmdb.manage", "cmdb.bulk_update"];
  });

  it("runs on the ticked items after a check, warns about synced ones and lists the skipped", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.click(await screen.findByLabelText("Select every configuration item shown"));
    await user.click(screen.getByRole("button", { name: "Run a command (2 selected)" }));
    await user.selectOptions(screen.getByLabelText("Command"), "Server: Retire");
    await user.click(screen.getByRole("button", { name: "Check" }));
    expect(state.previewed).toHaveBeenCalledWith({ key: "retire", target: ["ci-1", "ci-2"] });
    expect(await screen.findByText("“Retire” will be run on 1 configuration item of 2.")).toBeInTheDocument();
    expect(screen.getByText(/1 of them is synced by an integration/)).toBeInTheDocument();
    expect(state.ran).not.toHaveBeenCalled();
    await user.click(screen.getByRole("button", { name: "Run on 1 configuration item" }));
    expect(state.ran).toHaveBeenCalledWith({ key: "retire", itemIds: ["ci-1"] });
    expect(await screen.findByRole("list", { name: "Skipped" })).toHaveTextContent("web-01: Rack is unknown.");
    expect(within(screen.getByRole("list", { name: "Skipped" })).getByRole("link", { name: "web-01" })).toBeInTheDocument();
  });

  it("sets fields chosen on the spot on everything the list shows", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page initial={{ type: "server" }} />);
    await user.click(await screen.findByRole("button", { name: "Bulk update" }));
    expect(screen.getByLabelText("Of type")).toHaveValue("server");
    expect(screen.queryByLabelText(/^Note to add/)).not.toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText("Add a field"), "Memory (GB)");
    await user.type(screen.getByLabelText("Memory (GB) value"), "64");
    await user.click(screen.getByRole("button", { name: "Check" }));
    expect(state.previewed).toHaveBeenCalledWith({ typeKey: "server", target: expect.objectContaining({ type: "server" }) });
    expect(await screen.findByText(/1 of them is synced by an integration/)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Update 1 configuration item" }));
    expect(state.ran).toHaveBeenCalledWith({ typeKey: "server", itemIds: ["ci-1"], patch: { ext: { ram_gb: 64 } } });
  });

  it("runs on everything the list shows, and forgets ticks when the list changes", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page initial={{ type: "server", expiring: true }} />);
    await user.click(await screen.findByLabelText("Select web-01"));
    await user.selectOptions(screen.getByLabelText("Status"), "Active");
    expect(screen.getByLabelText("Select web-01")).not.toBeChecked();
    await user.click(screen.getByRole("button", { name: "Run a command" }));
    await user.selectOptions(screen.getByLabelText("Command"), "Server: Retire");
    await user.click(screen.getByRole("button", { name: "Check" }));
    expect(state.previewed).toHaveBeenCalledWith({ key: "retire", target: expect.objectContaining({ type: "server", status: "Active", expiring: true }) });
  });

  it("leaves commands to people who can't bulk update", async () => {
    state.permissions = ["cmdb.read", "cmdb.manage"];
    await renderWithRouter(<Page />);
    expect(await screen.findByRole("button", { name: "Run a command" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Bulk update/ })).not.toBeInTheDocument();
  });

  it("isn't offered to people who can only read", async () => {
    state.permissions = ["cmdb.read"];
    await renderWithRouter(<Page />);
    expect(await screen.findByText("web-01")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Run a command/ })).not.toBeInTheDocument();
    expect(screen.queryByLabelText("Select web-01")).not.toBeInTheDocument();
  });
});

describe("the list's address", () => {
  it("keeps what's usable and drops the rest", () => {
    expect(readCiListSearch({ q: 42, type: "server", status: "Active", notSeen: 30, expiring: true, filter: { "==": [1, 1] } })).toEqual({
      q: "42", type: "server", status: "Active", notSeen: 30, expiring: true, filter: '{"==":[1,1]}',
    });
    expect(readCiListSearch({ q: "", status: "Broken", notSeen: 5, expiring: "yes", filter: 3 })).toEqual({});
  });

  it("includes derived types, as the type filter does", () => {
    expect(JSON.parse(toAdvanced({ type: "computer", notSeen: 7 }, types))).toEqual({
      and: [{ in: [{ var: "typeKey" }, ["computer", "server"]] }, { "<": [{ var: "lastSeenAt" }, { ago: [7, "days"] }] }],
    });
    expect(toAdvanced({}, types)).toBe("true");
  });
});
