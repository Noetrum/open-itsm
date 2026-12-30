import * as confirms from "@/components/ui/confirm";
import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { ResolvedType } from "@/api/client";
import type { Lifecycle, ValueList } from "@/api/configuration";
import { renderWithRouter } from "@/test/renderWithRouter";
import { LifecycleSection } from "./LifecycleSection";
import { buildLifecycle, lifecycleAdvice, lifecycleErrors, type Status } from "./lifecycleModel";

const status = (key: string, stateCategory: Status["stateCategory"], isActive = true) => ({ key, label: key.charAt(0).toUpperCase() + key.slice(1), sortOrder: 0, isActive, stateCategory, parentKey: null });
const statuses = [status("open", "New"), status("doing", "Active"), status("done", "Closed")];

describe("lifecycle checks", () => {
  it("needs a list whose values all have a state, and an open status in use to start in", () => {
    expect(lifecycleErrors("", [], "")).toHaveProperty("statusListKey");
    expect(lifecycleErrors("l", [status("open", null)], "open")).toHaveProperty("statusListKey");
    expect(lifecycleErrors("l", statuses, "done")).toHaveProperty("initialStatus");
    expect(lifecycleErrors("l", [status("open", "New", false)], "open")).toHaveProperty("initialStatus");
    expect(lifecycleErrors("l", statuses, "open")).toEqual({});
  });

  it("points out statuses nothing leads to and lifecycles that can't finish", () => {
    expect(lifecycleAdvice(statuses, "open", { open: ["doing"], doing: ["open", "done"] })).toEqual([]);
    expect(lifecycleAdvice(statuses, "open", { open: ["doing"] })).toEqual([expect.stringContaining("Nothing leads to Done"), expect.stringContaining("never be finished")]);
    // A retired status isn't a way through, nor worth a warning itself.
    expect(lifecycleAdvice([status("open", "New"), status("old", "Active", false), status("done", "Closed")], "open", { open: ["old"], old: ["done"] })).toHaveLength(2);
  });

  it("drops moves of statuses the list doesn't have", () => {
    expect(buildLifecycle("l", statuses, "open", { open: ["done", "gone", "doing"], gone: ["open"], doing: [] })).toEqual({ statusListKey: "l", initialStatus: "open", transitions: { open: ["doing", "done"] } });
  });
});

const state = vi.hoisted(() => ({ lifecycle: undefined as unknown, set: vi.fn(), remove: vi.fn(), other: undefined as unknown }));
vi.mock("@/api/queries", () => ({ useTypes: () => ({ data: [{ key: "incident", name: "Incident" }] }), useMe: () => ({ data: { permissions: [{ permission: "metadata.manage", scopes: [] }] } }) }));
vi.mock("@/api/catalog", () => ({ useValueLists: () => ({ data: [{ key: "statuses", name: "Statuses" }, { key: "sites", name: "Sites" }] }) }));
vi.mock("@/api/configuration", () => ({
  useLifecycle: () => ({ isPending: false, isError: false, data: state.lifecycle }),
  useSetLifecycle: () => ({ mutate: state.set, reset: vi.fn(), isPending: false, error: null }),
  useDeleteLifecycle: () => ({ mutate: state.remove, reset: vi.fn(), isPending: false, error: null }),
  useValueList: (key: string | null) => ({ isPending: false, error: null, data: key === null ? undefined : state.other }),
}));

const type = { key: "outage", name: "Outage" } as ResolvedType;
const lifecycle: Lifecycle = { declaredOn: "incident", isCore: false, statusListKey: "statuses", initialStatus: "open", statuses, transitions: { open: ["doing"], doing: ["done"] } };

beforeEach(() => {
  state.set.mockReset();
  state.remove.mockReset();
});

describe("LifecycleSection", () => {
  it("shows an inherited lifecycle and starts the type's own from a copy, without an ETag", async () => {
    state.lifecycle = { lifecycle, etag: undefined };
    const user = userEvent.setup();
    renderWithRouter(<LifecycleSection type={type} />);
    expect(await screen.findByRole("link", { name: "Incident" })).toHaveAttribute("href", "/types/incident");
    expect(screen.queryByRole("button", { name: "Remove" })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Give it its own lifecycle" }));
    await user.click(screen.getByRole("checkbox", { name: "Open to Done" }));
    await user.click(screen.getByRole("checkbox", { name: "Doing to Done" }));
    await user.click(screen.getByRole("button", { name: "Save lifecycle" }));
    expect(state.set).toHaveBeenCalledWith({ lifecycle: { statusListKey: "statuses", initialStatus: "open", transitions: { open: ["doing", "done"] } }, etag: undefined }, expect.anything());
  });

  it("changes and removes the type's own lifecycle with its ETag", async () => {
    state.lifecycle = { lifecycle: { ...lifecycle, declaredOn: "outage" }, etag: '"7"' };
    vi.spyOn(confirms, "confirmAction").mockResolvedValue(true);
    const user = userEvent.setup();
    renderWithRouter(<LifecycleSection type={type} />);
    await user.click(await screen.findByRole("button", { name: "Remove" }));
    expect(state.remove).toHaveBeenCalledWith({ etag: '"7"' });
    await user.click(screen.getByRole("button", { name: "Edit lifecycle" }));
    await user.click(screen.getByRole("checkbox", { name: "Doing to Done" }));
    expect(within(screen.getByRole("form", { name: "Lifecycle" })).getByText(/never be finished/)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Save lifecycle" }));
    expect(state.set).toHaveBeenCalledWith(expect.objectContaining({ etag: '"7"' }), expect.anything());
  });

  it("refuses a list whose values aren't statuses", async () => {
    state.lifecycle = { lifecycle, etag: undefined };
    state.other = { list: { values: [status("hq", null)] } as Partial<ValueList> };
    const user = userEvent.setup();
    renderWithRouter(<LifecycleSection type={type} />);
    await user.click(await screen.findByRole("button", { name: "Give it its own lifecycle" }));
    await user.selectOptions(screen.getByRole("combobox", { name: /Statuses from/ }), "Sites");
    expect(screen.getByText(/needs a state/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Save lifecycle" })).toBeDisabled();
  });
});
