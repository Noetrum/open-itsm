import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { InstalledSoftware } from "@/cmdb/InstalledSoftware";
import { SoftwareListPage, SoftwarePage } from "@/routes/SoftwarePage";
import { renderWithRouter } from "@/test/renderWithRouter";

const entry = (name: string, version: string | null = "1.0") => ({ softwareId: name, name, publisher: null as string | null, version, firstSeenAt: "2026-12-01T00:00:00Z" });

const state = vi.hoisted(() => ({
  onItem: { reportedAt: null as string | null, source: null as string | null, items: [] as unknown[] },
  versions: [] as (string | undefined)[],
}));

const page = (items: unknown[]) => ({ isPending: false, isError: false, data: { pages: [{ items, next: null }] }, hasNextPage: false, isFetchingNextPage: false, fetchNextPage: vi.fn() });

vi.mock("@/api/queries", () => ({
  useTypes: () => ({ data: [{ key: "server", name: "Server" }] }),
  useItemSoftware: () => ({ isPending: false, isError: false, data: state.onItem }),
  useSoftwareList: (q: string) => page(q === "none" ? [] : [{ id: "s1", name: "nginx", publisher: "Debian", devices: 1 }]),
  useSoftware: () => ({ isPending: false, isError: false, data: { id: "s1", name: "nginx", publisher: "Debian", devices: 3, versions: [{ version: "1.24", devices: 2 }, { version: null, devices: 1 }] } }),
  useSoftwareItems: (_: string, version: string | undefined) => {
    state.versions.push(version);
    return page([{ itemId: "ci-1", name: "web-01", typeKey: "server", status: "Active", version: "1.24", firstSeenAt: "2026-12-01T00:00:00Z" }]);
  },
}));

describe("InstalledSoftware", () => {
  beforeEach(() => {
    state.onItem = { reportedAt: "2026-12-20T00:00:00Z", source: "fleet", items: [] };
  });

  it("isn't there for items that never reported any", async () => {
    state.onItem = { reportedAt: null, source: null, items: [] };
    await renderWithRouter(
      <>
        <p>page</p>
        <InstalledSoftware id="ci-1" />
      </>,
    );
    expect(await screen.findByText("page")).toBeInTheDocument();
    expect(screen.queryByText(/Installed software/)).not.toBeInTheDocument();
  });

  it("shows the first of a long list, filters all of it, and shows the rest when asked", async () => {
    state.onItem.items = Array.from({ length: 30 }, (_, i) => entry(`lib${String(i).padStart(2, "0")}`, i === 0 ? null : "1.0"));
    await renderWithRouter(<InstalledSoftware id="ci-1" />);
    expect(await screen.findByRole("heading", { name: "Installed software (30)" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "lib00" })).toHaveAttribute("href", "/cmdb/software/lib00");
    expect(screen.queryByText("lib25")).not.toBeInTheDocument();

    await userEvent.type(screen.getByLabelText(/Filter/), "LIB25");
    expect(screen.getAllByRole("link")).toHaveLength(1);
    await userEvent.clear(screen.getByLabelText(/Filter/));
    await userEvent.click(screen.getByRole("button", { name: "Show all 30" }));
    expect(screen.getAllByRole("link")).toHaveLength(30);
  });
});

describe("Software pages", () => {
  it("lists programs and searches them", async () => {
    const onSearch = vi.fn();
    await renderWithRouter(<SoftwareListPage q="" onSearch={onSearch} />);
    expect(await screen.findByRole("link", { name: "nginx" })).toHaveAttribute("href", "/cmdb/software/s1");
    expect(screen.getByText("1 device")).toBeInTheDocument();
    await userEvent.type(screen.getByLabelText("Search"), "ssl{Enter}");
    expect(onSearch).toHaveBeenCalledWith("ssl");
  });

  it("limits the devices to a version, also an unknown one", async () => {
    await renderWithRouter(<SoftwarePage id="s1" />);
    expect(await screen.findByRole("link", { name: "web-01" })).toHaveAttribute("href", "/cmdb/ci-1");
    expect(state.versions.at(-1)).toBeUndefined();
    await userEvent.selectOptions(screen.getByLabelText("Version"), "1.24 (2)");
    expect(state.versions.at(-1)).toBe("1.24");
    await userEvent.selectOptions(screen.getByLabelText("Version"), "Unknown (1)");
    expect(state.versions.at(-1)).toBe("");
    await userEvent.selectOptions(screen.getByLabelText("Version"), "Any");
    expect(state.versions.at(-1)).toBeUndefined();
  });
});
