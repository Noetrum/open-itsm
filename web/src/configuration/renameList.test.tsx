import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/api/client";
import { ValueListPage } from "@/routes/ValueListsPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({ isCore: false, rename: vi.fn(), error: null as unknown }));

vi.mock("@/api/catalog", () => ({ useValueLists: () => ({ data: [] }) }));
vi.mock("@/api/configuration", () => ({
  useValueList: (key: string | null) =>
    key === null
      ? { data: undefined, error: null }
      : { error: null, data: { etag: '"3"', list: { key: "areas", name: "Areas", description: null, isCore: state.isCore, parentListKey: null, usedBy: ["incident.area"], values: [] } } },
  useSaveValueList: () => ({ mutate: vi.fn(), isPending: false, error: null }),
  useDeleteValueList: () => ({ mutate: vi.fn(), isPending: false, error: null }),
  useRenameValueList: () => ({ mutate: state.rename, isPending: false, error: state.error }),
}));

beforeEach(() => {
  state.isCore = false;
  state.error = null;
  state.rename.mockReset();
});

describe("changing a list's key", () => {
  it("sends the new key with the ETag, once it's a valid one", async () => {
    renderWithRouter(<ValueListPage listKey="areas" />);
    await userEvent.click(await screen.findByRole("button", { name: "Change key" }));
    const key = screen.getByLabelText(/^New key/);
    expect(screen.getByRole("button", { name: "Change key" })).toBeDisabled();
    await userEvent.clear(key);
    await userEvent.type(key, "Our Areas");
    await userEvent.click(screen.getByRole("button", { name: "Change key" }));
    expect(screen.getByText(/Use 2 to 63 lowercase letters/)).toBeInTheDocument();
    expect(state.rename).not.toHaveBeenCalled();
    await userEvent.clear(key);
    await userEvent.type(key, "our_areas");
    await userEvent.click(screen.getByRole("button", { name: "Change key" }));
    expect(state.rename.mock.lastCall?.[0]).toEqual({ key: "areas", newKey: "our_areas", etag: '"3"' });
  });

  it("shows why the server refused", async () => {
    state.error = new ApiError(409, { title: "Conflict", status: 409, detail: "Value list 'areas' is behind the built-in field incident.category, so its key can't change." } as never);
    renderWithRouter(<ValueListPage listKey="areas" />);
    await userEvent.click(await screen.findByRole("button", { name: "Change key" }));
    expect(await screen.findByText(/behind the built-in field/)).toBeInTheDocument();
  });

  it("isn't offered for lists that come with Noetrum", async () => {
    state.isCore = true;
    renderWithRouter(<ValueListPage listKey="areas" />);
    expect(await screen.findByText(/comes with Noetrum/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Change key" })).not.toBeInTheDocument();
  });
});
