import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { CiPage } from "@/routes/CmdbPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({ unlink: vi.fn(), permissions: ["cmdb.read", "cmdb.manage"] }));

const item = {
  id: "ci-1",
  typeKey: "server",
  name: "web-01",
  description: null,
  status: "Active",
  ownerGroup: null,
  ext: {},
  externalSource: "discovery",
  externalId: "host-1",
  createdAt: "2026-12-01T00:00:00Z",
  updatedAt: "2026-12-01T00:00:00Z",
  lastSeenAt: "2026-12-26T00:00:00Z",
  missingSince: null as string | null,
};

const idle = { mutate: vi.fn(), isPending: false, error: null };

vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: state.permissions.map((permission) => ({ permission, scopes: ["All"] })) } }),
  useTypes: () => ({ data: [{ key: "server", name: "Server", family: "ConfigurationItem", isAbstract: false }] }),
  useType: () => ({ data: { key: "server", fields: [] } }),
  useConfigurationItem: () => ({ isPending: false, isError: false, data: { item, etag: '"5"' } }),
  useUpdateConfigurationItem: () => idle,
  useUnlinkConfigurationItem: () => ({ mutate: state.unlink, isPending: false, error: null }),
  useRelationships: () => ({ isPending: false, isError: false, data: [] }),
  useAddRelationship: () => idle,
  useRemoveRelationship: () => idle,
  useItemWorkItems: () => ({ isPending: false, isError: false, data: [] }),
  useConfigurationItems: () => ({ isPending: false, isError: false, data: { pages: [] } }),
  useCreateConfigurationItem: () => idle,
}));

describe("CiPage", () => {
  it("lets CMDB managers unlink a synced item with its ETag", async () => {
    vi.spyOn(window, "confirm").mockReturnValue(true);
    await renderWithRouter(<CiPage id="ci-1" />);
    expect(await screen.findByText(/Synced by discovery as host-1/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Unlink" }));
    expect(state.unlink).toHaveBeenCalledWith({ id: "ci-1", etag: '"5"' });
  });

  it("says when the integration no longer has the item", async () => {
    const { unmount } = await renderWithRouter(<CiPage id="ci-1" />);
    expect(await screen.findByText(/Synced by discovery/)).not.toHaveTextContent("missing");
    unmount();
    item.missingSince = "2026-12-26T12:00:00Z";
    await renderWithRouter(<CiPage id="ci-1" />);
    expect(await screen.findByText(/Synced by discovery/)).toHaveTextContent(/missing there since Dec 26, 2026/);
    item.missingSince = null;
  });

  it("offers no unlink to readers", async () => {
    state.permissions = ["cmdb.read"];
    await renderWithRouter(<CiPage id="ci-1" />);
    expect(await screen.findByText(/Synced by discovery/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Unlink" })).not.toBeInTheDocument();
  });
});
