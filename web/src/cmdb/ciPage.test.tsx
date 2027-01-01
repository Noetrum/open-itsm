import * as confirms from "@/components/ui/confirm";
import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { CiPage } from "@/routes/CmdbPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({ unlink: vi.fn(), run: vi.fn(), runError: null as Error | null, rules: [] as object[], commands: [{ key: "retire", name: "Retire" }], permissions: ["cmdb.read", "cmdb.manage", "cmdb.read_history"] }));

const item = {
  id: "ci-1",
  typeKey: "server",
  name: "web-01",
  description: null,
  status: "Active",
  ownerGroup: null,
  ext: {} as Record<string, string>,
  externalSource: "discovery",
  externalId: "host-1",
  createdAt: "2026-12-01T00:00:00Z",
  updatedAt: "2026-12-01T00:00:00Z",
  lastSeenAt: "2026-12-26T00:00:00Z",
  missingSince: null as string | null,
  sources: [{ source: "discovery", externalId: "host-1", linkedAt: "2026-12-01T00:00:00Z", lastSeenAt: "2026-12-26T00:00:00Z", missingSince: null as string | null }],
  fieldSources: { name: "client:discovery" } as Record<string, string>,
};

const idle = { mutate: vi.fn(), isPending: false, error: null };

vi.mock("@/api/queries", () => ({
  useMyCiCommands: () => ({ data: state.commands }),
  useRunCiCommand: () => ({ mutate: state.run, isPending: false, error: state.runError, variables: { key: "retire" } }),
  useMe: () => ({ data: { permissions: state.permissions.map((permission) => ({ permission, scopes: ["All"] })) } }),
  useTypes: () => ({ data: [{ key: "server", name: "Server", family: "ConfigurationItem", isAbstract: false }] }),
  useType: () => ({ data: { key: "server", fields: [{ key: "rack", label: "Rack", type: "Text", order: 1, options: [], choices: [] }, { key: "secret", label: "Secret", type: "Text", order: 2, options: [], choices: [] }], rules: state.rules } }),
  useConfigurationItem: () => ({ isPending: false, isError: false, data: { item, etag: '"5"' } }),
  useUpdateConfigurationItem: () => idle,
  useUnlinkConfigurationItem: () => ({ mutate: state.unlink, isPending: false, error: null }),
  useRelationships: () => ({ isPending: false, isError: false, data: [] }),
  useAddRelationship: () => idle,
  useRemoveRelationship: () => idle,
  useItemAgreements: () => ({ isPending: true }),
  useItemWorkItems: () => ({ isPending: false, isError: false, data: [] }),
  useItemHistory: () => ({ isPending: false, isError: false, data: { entries: [{ id: "h1", kind: "Changed", occurredAt: "2026-12-02T00:00:00Z", actor: { kind: "Person", personId: "p1", displayName: "Nina Agent", automationRule: null }, note: null, changes: [
    { field: "ext.rack", old: "Z1", new: "Z2", oldDisplay: null, newDisplay: null, ruleKey: null },
    { field: "ownerGroupId", old: null, new: "g1", oldDisplay: null, newDisplay: "Network", ruleKey: null },
  ] }] } }),
  useItemSoftware: () => ({ isPending: false, isError: false, data: { reportedAt: null, source: null, items: [] } }),
  useConfigurationItems: () => ({ isPending: false, isError: false, data: { pages: [] } }),
  useCreateConfigurationItem: () => idle,
}));

describe("CiPage", () => {
  it("shows who changed what, with the type's labels", async () => {
    await renderWithRouter(<CiPage id="ci-1" />);
    expect(await screen.findByRole("heading", { name: "History" })).toBeInTheDocument();
    expect(screen.getByText("Nina Agent")).toBeInTheDocument();
    const lines = screen.getAllByRole("listitem").map((l) => l.textContent);
    expect(lines).toContain("Rack: Z1 → Z2");
    expect(lines).toContain("Support group: — → Network");
  });

  it("shows every field of the edit form, also without a value, unless its rules hide it", async () => {
    const { unmount } = await renderWithRouter(<CiPage id="ci-1" />);
    await screen.findByRole("heading", { name: "web-01" });
    const shown = () => screen.getAllByRole("term").map((t) => [t.textContent, t.nextElementSibling?.textContent]);
    expect(shown()).toEqual([["Name", "web-01"], ["Status", "Active"], ["Support group", "—Not set"], ["Description", "—Not set"], ["Rack", "—Not set"], ["Secret", "—Not set"]]);
    unmount();

    state.rules = [{ ruleKey: "show_secret", declaredOn: "server", kind: "Visible", fieldKey: "secret", condition: { "==": [{ var: "ext.rack" }, "A1"] }, order: 1 }];
    const again = await renderWithRouter(<CiPage id="ci-1" />);
    await screen.findByRole("heading", { name: "web-01" });
    expect(shown().map(([label]) => label)).not.toContain("Secret");
    again.unmount();

    // A value that's there isn't kept from view.
    item.ext = { secret: "s3" };
    await renderWithRouter(<CiPage id="ci-1" />);
    await screen.findByRole("heading", { name: "web-01" });
    expect(shown()).toContainEqual(["Secret", "s3"]);
    item.ext = {};
    state.rules = [];
  });

  it("runs a command with the item's ETag, and says why one was refused", async () => {
    state.runError = new Error("Rack isn't a field of this type.");
    await renderWithRouter(<CiPage id="ci-1" />);
    await userEvent.click(await screen.findByRole("button", { name: "Retire" }));
    expect(state.run).toHaveBeenCalledWith({ key: "retire", etag: '"5"' });
    expect(screen.getByRole("alert")).toHaveTextContent("“Retire” wasn't applied. Rack isn't a field of this type.");
    state.runError = null;
  });

  it("doesn't offer commands to people who can only read", async () => {
    state.permissions = ["cmdb.read"];
    await renderWithRouter(<CiPage id="ci-1" />);
    expect(await screen.findByRole("heading", { name: "web-01" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Retire" })).not.toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "History" })).not.toBeInTheDocument();
    state.permissions = ["cmdb.read", "cmdb.manage", "cmdb.read_history"];
  });

  it("lets CMDB managers unlink a synced item with its ETag", async () => {
    vi.spyOn(confirms, "confirmAction").mockResolvedValue(true);
    await renderWithRouter(<CiPage id="ci-1" />);
    expect(await screen.findByText(/Synced by discovery as host-1/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Unlink" }));
    expect(state.unlink).toHaveBeenCalledWith({ id: "ci-1", source: "discovery", etag: '"5"' });
  });

  it("says when the integration no longer has the item", async () => {
    const { unmount } = await renderWithRouter(<CiPage id="ci-1" />);
    expect(await screen.findByText(/Synced by discovery/)).not.toHaveTextContent("missing");
    unmount();
    item.sources[0].missingSince = "2026-12-26T12:00:00Z";
    await renderWithRouter(<CiPage id="ci-1" />);
    expect(await screen.findByText(/Synced by discovery/)).toHaveTextContent(/missing there since Dec 26, 2026/);
    item.sources[0].missingSince = null;
  });

  it("lists every integration that syncs the item, and unlinks the one chosen", async () => {
    state.unlink.mockReset();
    vi.spyOn(confirms, "confirmAction").mockResolvedValue(true);
    item.sources.push({ source: "intune", externalId: "dev-9", linkedAt: "2026-12-02T00:00:00Z", lastSeenAt: null as unknown as string, missingSince: null });
    await renderWithRouter(<CiPage id="ci-1" />);
    expect(await screen.findByText(/Synced by intune as dev-9/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Unlink intune" }));
    expect(state.unlink).toHaveBeenCalledWith({ id: "ci-1", source: "intune", etag: '"5"' });
    item.sources.pop();
  });

  it("says who set a field when several did", async () => {
    item.ext = { rack: "A1" };
    const { unmount } = await renderWithRouter(<CiPage id="ci-1" />);
    expect(await screen.findByText("A1")).toBeInTheDocument();
    expect(screen.queryByText(/Set by/)).not.toBeInTheDocument();
    unmount();
    item.fieldSources = { name: "client:discovery", "ext.rack": "people" };
    await renderWithRouter(<CiPage id="ci-1" />);
    expect(await screen.findByText("Set by People")).toBeInTheDocument();
    expect(screen.getByText(/Name set by discovery\./)).toBeInTheDocument();
    item.ext = {};
  });

  it("offers no unlink to readers", async () => {
    state.permissions = ["cmdb.read"];
    await renderWithRouter(<CiPage id="ci-1" />);
    expect(await screen.findByText(/Synced by discovery/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Unlink" })).not.toBeInTheDocument();
  });
});
