import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { Release } from "@/api/queries";
import { NewReleasePage, ReleasePage } from "@/routes/ReleasePages";
import { renderWithRouter } from "@/test/renderWithRouter";
import { changeWarning } from "./releaseModel";

const { save, change, confirmAction, state } = vi.hoisted(() => ({
  save: vi.fn<(change: { request: object; existing?: object }) => void>(),
  change: vi.fn(),
  confirmAction: vi.fn<() => Promise<boolean>>(),
  state: { permissions: [] as { permission: string }[] },
}));
const spring: Release = {
  id: "r-1",
  name: "Spring",
  status: "InProgress",
  description: null,
  plan: "First the database.",
  plannedStartAt: "2027-03-01T20:00:00Z",
  plannedEndAt: "2027-03-02T02:00:00Z",
  changes: [
    { id: "c-1", number: "CHG000001", title: "Upgrade", statusLabel: "Scheduled", stateCategory: "Active", plannedStartAt: "2027-03-01T18:00:00Z", plannedEndAt: "2027-03-01T22:00:00Z" },
    { id: "c-2", number: "CHG000002", title: "Patch", statusLabel: "Closed", stateCategory: "Closed", plannedStartAt: null, plannedEndAt: null },
  ],
  hiddenChanges: 2,
  updatedAt: "2027-01-01T00:00:00Z",
  version: '"6"',
};
const loaded = <T,>(data: T) => ({ isPending: false, isError: false, error: null, data });

vi.mock("@/components/ui/confirm", () => ({ confirmAction }));
vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: state.permissions } }),
  useRelease: () => loaded(spring),
  useSaveRelease: () => ({ mutate: save, isPending: false, error: null }),
  useDeleteRelease: () => ({ mutate: vi.fn(), isPending: false, error: null }),
  useReleaseChange: () => ({ mutate: change, isPending: false, isError: false, error: null }),
  useWorkItems: () => loaded({ pages: [{ items: [{ id: "c-1", number: "CHG000001", title: "Upgrade" }, { id: "c-3", number: "CHG000003", title: "Firewall" }] }] }),
}));

beforeEach(() => {
  vi.clearAllMocks();
  state.permissions = [{ permission: "releases.read" }, { permission: "releases.manage" }];
});

it("points out changes that don't fit the release", () => {
  const [upgrade, patch] = spring.changes;
  if (!upgrade || !patch) throw new Error("The sample release has two changes");
  expect(changeWarning(upgrade, spring)).toBe("Outside the release");
  expect(changeWarning({ ...upgrade, stateCategory: "Closed" }, spring)).toBeNull();
  expect(changeWarning({ ...upgrade, plannedStartAt: "2027-03-01T20:00:00Z" }, spring)).toBeNull();
  expect(changeWarning(upgrade, { ...spring, status: "Completed" })).toBe("Still open");
  expect(changeWarning(patch, { ...spring, status: "Completed" })).toBeNull();
});

describe("ReleasePage", () => {
  it("shows the changes, and how many others there are", async () => {
    state.permissions = [{ permission: "releases.read" }];
    await renderWithRouter(<ReleasePage id="r-1" />);
    expect(within(await screen.findByRole("row", { name: /CHG000001/ })).getByText("Outside the release")).toBeVisible();
    expect(screen.getByText(/2 other changes aren't shown/)).toBeVisible();
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });

  it("adds changes that aren't in it yet, and takes them out", async () => {
    await renderWithRouter(<ReleasePage id="r-1" />);
    await userEvent.click(await screen.findByRole("button", { name: "Add" }));
    await userEvent.type(screen.getByLabelText("Find a change"), "fire{Enter}");
    expect(screen.queryByRole("button", { name: "Add CHG000001" })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add CHG000003" }));
    await userEvent.click(screen.getByRole("button", { name: "Remove CHG000002" }));
    expect(change.mock.calls).toEqual([[{ changeId: "c-3", add: true }], [{ changeId: "c-2", add: false }]]);
  });

  it("asks before completing it with open changes", async () => {
    confirmAction.mockResolvedValueOnce(false).mockResolvedValueOnce(true);
    await renderWithRouter(<ReleasePage id="r-1" />);
    await userEvent.click(await screen.findByRole("button", { name: "Edit" }));
    await userEvent.selectOptions(screen.getByLabelText("Status"), "Completed");
    await userEvent.click(screen.getByRole("button", { name: "Save release" }));
    expect(save).not.toHaveBeenCalled();
    await userEvent.click(screen.getByRole("button", { name: "Save release" }));
    expect(save.mock.calls[0]?.[0]).toMatchObject({ existing: { id: "r-1", version: '"6"' }, request: { status: "Completed", plannedStartAt: "2027-03-01T20:00:00Z" } });
  });
});

it("saves a new release", async () => {
  await renderWithRouter(<NewReleasePage />);
  await userEvent.type(await screen.findByLabelText(/^Name/), "Autumn");
  await userEvent.click(screen.getByRole("button", { name: "Save release" }));
  expect(save.mock.calls[0]?.[0]).toEqual({ request: { name: "Autumn", status: "Planning", description: null, plan: null, plannedStartAt: null, plannedEndAt: null } });
});
