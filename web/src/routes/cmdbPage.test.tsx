import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { CiListQuery } from "@/api/queries";
import { readCiListSearch, toAdvanced, type CiListSearch } from "@/cmdb/ciListSearch";
import { CmdbPage } from "@/routes/CmdbPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({ queries: [] as CiListQuery[] }));

const ciType = (key: string, name: string, parentKey: string | null) => ({ key, name, description: null, family: "ConfigurationItem" as const, parentKey, isAbstract: false, isCore: true });
const types = [ciType("computer", "Computer", null), ciType("server", "Server", "computer"), { ...ciType("incident", "Incident", null), family: "WorkItem" as const }];

vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: [{ permission: "cmdb.read" }] } }),
  useMyPerson: () => ({ data: undefined }),
  useGroups: () => ({ isPending: true }),
  useTypes: () => ({ isPending: false, isError: false, data: types }),
  useType: () => ({ isPending: false, isError: false, data: { fields: [{ key: "ram_gb", label: "Memory (GB)", type: "WholeNumber", options: [], choices: [], maxLength: null }] } }),
  useConfigurationItems: (query: CiListQuery) => {
    state.queries.push(query);
    const items = [
      { id: "ci-1", typeKey: "server", name: "web-01", status: "Active", updatedAt: "2026-12-01T00:00:00Z", lastSeenAt: "2026-12-20T00:00:00Z" },
      { id: "ci-2", typeKey: "server", name: "hand-made", status: "Active", updatedAt: "2026-12-01T00:00:00Z", lastSeenAt: null },
    ];
    return { isPending: false, isError: false, data: { pages: [{ items }] }, hasNextPage: false };
  },
}));

const changed = vi.fn<(search: CiListSearch) => void>();

function Page({ initial = {} }: { initial?: CiListSearch }) {
  const [search, setSearch] = useState(initial);
  return (
    <CmdbPage
      search={search}
      onSearchChange={(next) => {
        changed(next);
        setSearch(next);
      }}
    />
  );
}

const lastFilter = () => JSON.parse(state.queries.at(-1)?.filter ?? "null") as unknown;
const servers = { "==": [{ var: "typeKey" }, "server"] };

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
